using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using ChristSays.Core.Bible;

namespace ChristSays.Tests;

/// <summary>Runs only when CHRISTSAYS_TEST_DB points at an empty test database, for example a local Postgres in Docker.</summary>
public sealed class SqlFactAttribute : FactAttribute
{
    public SqlFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CHRISTSAYS_TEST_DB")))
            Skip = "Set CHRISTSAYS_TEST_DB to a test database connection string to run API tests.";
    }
}

public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public ApiFactory()
    {
        Environment.SetEnvironmentVariable("ConnectionStrings__ChristSays", Environment.GetEnvironmentVariable("CHRISTSAYS_TEST_DB"));
        Environment.SetEnvironmentVariable("Jwt__SigningKey", "integration-test-signing-key-0123456789abcdef");
        Environment.SetEnvironmentVariable("Bible__AutoImport", "false");
    }

    /// <summary>Loads two small chapters instead of the whole Bible, so tests don't need the internet.</summary>
    public async Task LoadFixtureBibleAsync()
    {
        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
        {
            await Add(archive, "41-MATengwebp.usfm", """
                \id MAT
                \c 11
                \p
                \v 25 At that time, Jesus answered,
                \v 28 \wj “Come to me, all you who labor and are heavily burdened, and I will give you rest.\wj*
                \v 29 \wj Take my yoke upon you and learn from me, for I am gentle and lowly in heart; and you will find rest for your souls.\wj*
                \v 30 \wj For my yoke is easy, and my burden is light.”\wj*
                """);
            await Add(archive, "44-JHNengwebp.usfm", """
                \id JHN
                \c 14
                \p
                \v 1 \wj “Don’t let your heart be troubled. Believe in God. Believe also in me.\wj*
                \v 27 \wj Peace I leave with you. My peace I give to you; not as the world gives, I give to you. Don’t let your heart be troubled, neither let it be fearful.\wj*
                """);
        }
        zip.Position = 0;
        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<BibleImporter>().ImportZipAsync(zip, CancellationToken.None);

        static async Task Add(ZipArchive archive, string name, string text)
        {
            await using var w = new StreamWriter(archive.CreateEntry(name).Open(), new UTF8Encoding(false));
            await w.WriteAsync(text);
        }
    }
}

public class ApiIntegrationTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [SqlFact]
    public async Task Ask_the_gospels_finds_the_words_of_Jesus()
    {
        using var factory = new ApiFactory();
        await factory.LoadFixtureBibleAsync();
        var client = factory.CreateClient();

        var tired = await client.GetFromJsonAsync<JsonElement>("/api/v1/ask?q=" + Uri.EscapeDataString("I'm worn out and exhausted"), Json);
        Assert.Equal("rest", tired.GetProperty("topic").GetProperty("slug").GetString());
        Assert.Contains(tired.GetProperty("passages").EnumerateArray(), p => p.GetProperty("reference").GetString()!.StartsWith("Matthew 11:28"));

        // A word that only the full-text search can find.
        var yoke = await client.GetFromJsonAsync<JsonElement>("/api/v1/ask?q=yoke", Json);
        var all = yoke.GetProperty("passages").EnumerateArray().Concat(yoke.GetProperty("moreWords").EnumerateArray());
        Assert.Contains(all, p => p.GetProperty("reference").GetString()!.StartsWith("Matthew 11:29"));

        var chapter = await client.GetFromJsonAsync<JsonElement>("/api/v1/bible/john/14", Json);
        var v27 = chapter.GetProperty("verses").EnumerateArray().Single(v => v.GetProperty("verse").GetInt32() == 27);
        Assert.True(v27.GetProperty("hasJesusWords").GetBoolean());

        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/v1/ask?q=")).StatusCode);
    }

    [SqlFact]
    public async Task Pray_keep_a_streak_and_save_a_verse()
    {
        using var factory = new ApiFactory();
        await factory.LoadFixtureBibleAsync();
        var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);

        var email = $"it-{Guid.NewGuid():N}@example.com";
        var reg = await client.PostAsJsonAsync("/api/v1/auth/register", new { email, password = "integration pass 1" });
        Assert.Equal(HttpStatusCode.OK, reg.StatusCode);
        var auth = await reg.Content.ReadFromJsonAsync<JsonElement>(Json);
        client.DefaultRequestHeaders.Authorization = new("Bearer", auth.GetProperty("tokens").GetProperty("accessToken").GetString());

        var today = DateTime.UtcNow.ToString("yyyy-MM-dd");
        var created = await client.PostAsJsonAsync("/api/v1/prayers", new { title = "Mum's surgery on Friday", category = "family" });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var prayerId = (await created.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("prayerId").GetString();

        var prayed = await client.PostAsJsonAsync($"/api/v1/prayers/{prayerId}/prayed", new { date = today });
        Assert.Equal(1, (await prayed.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("prayedCount").GetInt32());

        var stats = await client.GetFromJsonAsync<JsonElement>($"/api/v1/me/stats?date={today}", Json);
        Assert.Equal(1, stats.GetProperty("streak").GetProperty("current").GetInt32());
        Assert.Equal(1, stats.GetProperty("praying").GetInt32());

        var answered = await client.PostAsJsonAsync($"/api/v1/prayers/{prayerId}/answered", new { answered = true, note = "It went well." });
        Assert.False((await answered.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("answeredAt").ValueKind == JsonValueKind.Null);
        var answeredList = await client.GetFromJsonAsync<JsonElement>("/api/v1/prayers?status=answered", Json);
        Assert.Equal(1, answeredList.GetArrayLength());

        var verseId = BibleBooks.VerseId(BibleBooks.FromCode("JHN")!.BookId, 14, 27);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsJsonAsync($"/api/v1/saved/{verseId}", new { note = "for hard days" })).StatusCode);
        var saved = await client.GetFromJsonAsync<JsonElement>("/api/v1/saved", Json);
        Assert.Equal("John 14:27", saved[0].GetProperty("passage").GetProperty("reference").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync("/api/v1/me")).StatusCode);
    }

    [SqlFact]
    public async Task Prayers_belong_to_their_owner()
    {
        using var factory = new ApiFactory();
        var a = await SignUpAsync(factory);
        var b = await SignUpAsync(factory);
        var created = await a.PostAsJsonAsync("/api/v1/prayers", new { title = "Private prayer" });
        var prayerId = (await created.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("prayerId").GetString();

        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync($"/api/v1/prayers/{prayerId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.DeleteAsync($"/api/v1/prayers/{prayerId}")).StatusCode);
        Assert.Equal(0, (await b.GetFromJsonAsync<JsonElement>("/api/v1/prayers", Json)).GetArrayLength());
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync("/api/v1/prayers")).StatusCode);
    }

    [SqlFact]
    public async Task Prayer_wall_praying_reports_and_blocks()
    {
        using var factory = new ApiFactory();
        var a = await SignUpAsync(factory);
        var b = await SignUpAsync(factory);
        var c = await SignUpAsync(factory);
        var d = await SignUpAsync(factory);

        var post = await a.PostAsJsonAsync("/api/v1/wall", new { body = "Please pray for my dad's recovery.", anonymous = true });
        Assert.Equal(HttpStatusCode.OK, post.StatusCode);
        var created = await post.Content.ReadFromJsonAsync<JsonElement>(Json);
        var postId = created.GetProperty("postId").GetString();
        Assert.Equal(JsonValueKind.Null, created.GetProperty("authorName").ValueKind);
        Assert.True(created.GetProperty("isMine").GetBoolean());

        Assert.Equal(HttpStatusCode.BadRequest, (await a.PostAsJsonAsync("/api/v1/wall", new { body = "visit https://spam.example" })).StatusCode);

        // Praying twice counts once; taking it back un-counts.
        await b.PostAsync($"/api/v1/wall/{postId}/praying", null);
        var twice = await (await b.PostAsync($"/api/v1/wall/{postId}/praying", null)).Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal(1, twice.GetProperty("prayingCount").GetInt32());
        Assert.True(twice.GetProperty("iPrayed").GetBoolean());
        var undone = await (await b.DeleteAsync($"/api/v1/wall/{postId}/praying")).Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal(0, undone.GetProperty("prayingCount").GetInt32());

        // A report hides the post from the reporter only, until three people report it.
        Assert.Equal(HttpStatusCode.NoContent, (await b.PostAsJsonAsync($"/api/v1/wall/{postId}/report", new { reason = "spam" })).StatusCode);
        Assert.DoesNotContain(await WallIdsAsync(b), id => id == postId);
        Assert.Contains(await WallIdsAsync(c), id => id == postId);
        await c.PostAsJsonAsync($"/api/v1/wall/{postId}/report", new { reason = "offensive" });
        await d.PostAsJsonAsync($"/api/v1/wall/{postId}/report", new { reason = "other" });
        var mine = await a.GetFromJsonAsync<JsonElement>("/api/v1/wall?mine=true", Json);
        Assert.True(mine.EnumerateArray().Single(p => p.GetProperty("postId").GetString() == postId).GetProperty("hidden").GetBoolean());

        // Blocking hides both people's posts from each other.
        var second = await (await a.PostAsJsonAsync("/api/v1/wall", new { body = "Thank you all for praying.", anonymous = false })).Content.ReadFromJsonAsync<JsonElement>(Json);
        var secondId = second.GetProperty("postId").GetString();
        var block = await (await c.PostAsync($"/api/v1/wall/{secondId}/block", null)).Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.DoesNotContain(await WallIdsAsync(c), id => id == secondId);
        var fromC = await (await c.PostAsJsonAsync("/api/v1/wall", new { body = "Pray for my exams." })).Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.DoesNotContain(await WallIdsAsync(a), id => id == fromC.GetProperty("postId").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/api/v1/me/blocks/{block.GetProperty("blockId").GetString()}")).StatusCode);
        Assert.Contains(await WallIdsAsync(c), id => id == secondId);

        Assert.Equal(HttpStatusCode.NotFound, (await b.DeleteAsync($"/api/v1/wall/{secondId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await a.DeleteAsync($"/api/v1/wall/{secondId}")).StatusCode);
    }

    private static async Task<List<string?>> WallIdsAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<JsonElement>("/api/v1/wall", Json)).EnumerateArray().Select(p => p.GetProperty("postId").GetString()).ToList();

    private static async Task<HttpClient> SignUpAsync(ApiFactory factory)
    {
        var client = factory.CreateClient();
        var reg = await client.PostAsJsonAsync("/api/v1/auth/register", new { email = $"it-{Guid.NewGuid():N}@example.com", password = "integration pass 1" });
        var auth = await reg.Content.ReadFromJsonAsync<JsonElement>(Json);
        client.DefaultRequestHeaders.Authorization = new("Bearer", auth.GetProperty("tokens").GetProperty("accessToken").GetString());
        return client;
    }
}
