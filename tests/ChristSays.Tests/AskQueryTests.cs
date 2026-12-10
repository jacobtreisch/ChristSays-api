using ChristSays.Core.Ask;

namespace ChristSays.Tests;

public class AskQueryTests
{
    [Theory]
    [InlineData("I'm so worried about money and paying rent", "money")]
    [InlineData("I can't stop worrying about tomorrow", "anxiety")]
    [InlineData("My dad passed away last week", "grief")]
    [InlineData("I feel so alone", "loneliness")]
    [InlineData("I can't forgive my brother for what he did", "forgiving")]
    [InlineData("I'm scared", "fear")]
    public void Matches_a_worry_to_a_topic(string question, string expected)
    {
        var topic = AskQuery.MatchTopic(question, AskQuery.Words(question));
        Assert.NotNull(topic);
        Assert.Equal(expected, topic.Slug);
    }

    [Fact]
    public void No_topic_for_an_unrelated_question()
    {
        Assert.Null(AskQuery.MatchTopic("blue bicycle", AskQuery.Words("blue bicycle")));
    }

    [Fact]
    public void Builds_a_safe_or_query_from_meaningful_words()
    {
        var q = AskQuery.BuildTsQuery(AskQuery.Words("Why do I keep worrying about tomorrow?!; DROP TABLE"), null);
        Assert.NotNull(q);
        Assert.Contains("worrying:*", q);
        Assert.Contains("tomorrow:*", q);
        Assert.DoesNotContain(";", q);
        Assert.DoesNotContain(" keep", q);
        Assert.All(q.Split(" | "), t => Assert.Matches("^[a-z]+(:\\*)?$", t));
    }

    [Fact]
    public void Nothing_to_search_gives_null()
    {
        Assert.Null(AskQuery.BuildTsQuery(AskQuery.Words("is it me?"), null));
    }

    [Fact]
    public void Words_drop_apostrophes_and_punctuation()
    {
        Assert.Equal(new[] { "dont", "know", "what", "to", "do" }, AskQuery.Words("Don't know what to do..."));
    }

    [Fact]
    public void Stems_common_endings()
    {
        Assert.Equal("worry", AskQuery.Stem("worried"));
        Assert.Equal("worry", AskQuery.Stem("worries"));
        Assert.Equal("pray", AskQuery.Stem("praying"));
    }
}
