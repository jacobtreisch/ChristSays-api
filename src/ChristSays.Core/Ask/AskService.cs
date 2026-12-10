using System.Text;
using Dapper;
using ChristSays.Core.Bible;
using ChristSays.Core.Common;
using ChristSays.Core.Content;
using ChristSays.Core.Data;

namespace ChristSays.Core.Ask;

public sealed record TopicDto(string Slug, string Name, string Icon, string Heading);

public sealed record AskResultDto(string Query, TopicDto? Topic, IReadOnlyList<PassageDto> Passages, IReadOnlyList<PassageDto> MoreWords, bool BibleLoaded);

/// <summary>
/// Ask the Gospels: someone types what's on their heart and gets the words of Jesus that speak to it.
/// No AI and nothing paid. Two parts:
/// 1. A hand-picked topic (anxiety, grief, forgiveness and so on) matched from the words they used, whose
///    passages come first.
/// 2. Postgres full-text search over the red-letter words only, for anything else that matches.
/// </summary>
public sealed class AskService(Db db)
{
    public const int MaxQueryLength = 300;

    public static IReadOnlyList<TopicDto> AllTopics() =>
        ContentLibrary.Topics.Select(t => new TopicDto(t.Slug, t.Name, t.Icon, t.Heading)).ToList();

    public async Task<AskResultDto> AskAsync(string? query, string? topicSlug, CancellationToken ct)
    {
        var q = (query ?? "").Trim();
        if (q.Length > MaxQueryLength) q = q[..MaxQueryLength];

        Topic? topic = null;
        if (!string.IsNullOrWhiteSpace(topicSlug))
            topic = ContentLibrary.Topics.FirstOrDefault(t => t.Slug.Equals(topicSlug.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw AppException.NotFound("We don't have that topic.");
        var words = AskQuery.Words(q);
        if (topic is null && words.Count == 0)
            throw AppException.BadRequest("empty_question", "Tell us what's on your heart, in a few words.");
        topic ??= AskQuery.MatchTopic(q, words);

        await using var conn = await db.OpenAsync(ct);
        var loaded = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*)::int FROM Verses WHERE JesusText IS NOT NULL") > 0;

        var passages = new List<PassageDto>();
        var taken = new List<(int From, int To)>();
        if (topic is not null && loaded)
        {
            foreach (var r in topic.References)
            {
                var p = await BibleRepository.PassageAsync(conn, r.StartId, r.EndId);
                if (p is null) continue;
                passages.Add(p);
                taken.Add((r.StartId, r.EndId));
            }
        }

        var more = new List<PassageDto>();
        var tsquery = AskQuery.BuildTsQuery(words, topic);
        if (tsquery is not null && loaded)
        {
            var rows = await conn.QueryAsync<BibleRepository.VerseRow>("""
                SELECT v.VerseId, v.Chapter::int AS Chapter, v.Verse::int AS Verse, v.Text, v.JesusText, v.Segments::text AS Segments
                FROM Verses v, to_tsquery('english', @tsquery) q
                WHERE v.JesusText IS NOT NULL AND v.SearchVector @@ q
                ORDER BY ts_rank_cd(v.SearchVector, q, 32) * CASE WHEN v.BookId BETWEEN 40 AND 43 THEN 1.5 ELSE 1.0 END DESC, v.VerseId
                LIMIT 40
                """, new { tsquery });
            foreach (var row in rows)
            {
                if (taken.Any(t => row.VerseId >= t.From && row.VerseId <= t.To)) continue;
                more.Add(BibleRepository.ToPassage([BibleRepository.ToVerse(row)]));
                if (more.Count >= (passages.Count > 0 ? 8 : 15)) break;
            }
        }

        var topicDto = topic is null ? null : new TopicDto(topic.Slug, topic.Name, topic.Icon, topic.Heading);
        return new AskResultDto(q, topicDto, passages, more, loaded);
    }
}

/// <summary>The text handling for Ask the Gospels, kept apart so it can be tested without a database.</summary>
public static class AskQuery
{
    // Common words that say nothing about the subject. Postgres drops its own stop words too.
    private static readonly HashSet<string> Filler =
    [
        "the", "and", "but", "for", "with", "about", "that", "this", "what", "when", "how", "why", "who", "can", "cant", "could",
        "would", "should", "feel", "feeling", "feels", "felt", "really", "very", "just", "much", "lot", "like", "don't", "dont",
        "know", "get", "got", "getting", "going", "have", "has", "had", "been", "being", "am", "are", "was", "were", "is", "im",
        "i'm", "ive", "i've", "my", "me", "myself", "you", "your", "jesus", "god", "lord", "say", "says", "said", "does", "do",
        "help", "need", "want", "today", "right", "now", "so", "too", "all", "any", "some", "from", "into", "over", "there",
        "they", "them", "their", "he", "she", "his", "her", "him", "it", "its", "not", "no", "yes", "of", "in", "on", "at", "to",
        "a", "an", "or", "if", "be", "by", "as", "up", "out", "still", "keep", "keeps", "make", "makes",
    ];

    /// <summary>Lower-case words made of letters (apostrophes dropped), in the order typed.</summary>
    public static IReadOnlyList<string> Words(string text)
    {
        var words = new List<string>();
        var sb = new StringBuilder();
        foreach (var c in text.ToLowerInvariant())
        {
            if (char.IsAsciiLetterLower(c)) sb.Append(c);
            else if (c is '\'' or '’') continue;
            else Flush();
        }
        Flush();
        return words;

        void Flush()
        {
            if (sb.Length > 0) words.Add(sb.ToString());
            sb.Clear();
        }
    }

    /// <summary>A rough English stem, enough to match "worrying" with "worry" or "tempted" with "temptation" keywords.</summary>
    public static string Stem(string w)
    {
        if (w.Length > 5 && w.EndsWith("ing")) return w[..^3];
        if (w.Length > 4 && w.EndsWith("ied")) return w[..^3] + "y";
        if (w.Length > 4 && w.EndsWith("ies")) return w[..^3] + "y";
        if (w.Length > 4 && w.EndsWith("ed")) return w[..^2];
        if (w.Length > 3 && w.EndsWith('s') && !w.EndsWith("ss")) return w[..^1];
        return w;
    }

    /// <summary>
    /// The topic whose keywords appear most in the question, or null. Each word of the question counts once per
    /// topic, so "worried, worrying" doesn't outweigh "money ... rent".
    /// </summary>
    public static Topic? MatchTopic(string query, IReadOnlyList<string> words)
    {
        var joined = " " + string.Join(' ', words) + " ";
        Topic? best = null;
        var bestScore = 0;
        foreach (var topic in ContentLibrary.Topics)
        {
            var single = topic.Keywords.Where(k => !k.Contains(' ')).ToHashSet();
            var stems = single.Select(Stem).ToHashSet();
            var score = topic.Keywords.Count(k => k.Contains(' ') && joined.Contains(" " + k + " ", StringComparison.Ordinal)) * 3;
            foreach (var w in words.Distinct())
            {
                if (single.Contains(w)) score += 2;
                else if (stems.Contains(Stem(w))) score += 1;
            }
            if (score > bestScore)
            {
                best = topic;
                bestScore = score;
            }
        }
        return best;
    }

    /// <summary>
    /// An OR query for Postgres to_tsquery, from the question's meaningful words (as prefixes) plus the topic's
    /// search terms. Only a-z letters reach the query, so it can't be malformed. Null when there's nothing to search.
    /// </summary>
    public static string? BuildTsQuery(IReadOnlyList<string> words, Topic? topic)
    {
        var terms = new List<string>();
        foreach (var w in words)
        {
            if (w.Length < 3 || Filler.Contains(w)) continue;
            var t = w.Length >= 5 ? $"{w}:*" : w;
            if (!terms.Contains(t)) terms.Add(t);
        }
        if (topic is not null)
        {
            foreach (var term in topic.SearchTerms.SelectMany(s => s.Split(' ', StringSplitOptions.RemoveEmptyEntries)))
            {
                var clean = new string(term.ToLowerInvariant().Where(char.IsAsciiLetterLower).ToArray());
                if (clean.Length >= 3 && !Filler.Contains(clean) && !terms.Contains(clean)) terms.Add(clean);
            }
        }
        return terms.Count == 0 ? null : string.Join(" | ", terms.Take(16));
    }
}
