using System.Net;
using System.Text;
using PuntoAI.Core.Spelling;
using Xunit;

namespace PuntoAI.Core.Tests;

public class LanguageToolTests
{
    private static string Json(params string[] matches) => "{\"matches\":[" + string.Join(",", matches) + "]}";

    private static string Match(int offset, int length, string rule, string category, string issue, params string[] replacements) =>
        "{\"message\":\"m\",\"offset\":" + offset + ",\"length\":" + length +
        ",\"replacements\":[" + string.Join(",", replacements.Select(r => "{\"value\":\"" + r + "\"}")) + "]," +
        "\"rule\":{\"id\":\"" + rule + "\",\"issueType\":\"" + issue + "\",\"category\":{\"id\":\"" + category + "\"}}}";

    private static (string Text, int Applied, int Skipped) Run(string text, string json, LanguageToolOptions? o = null) =>
        LanguageToolClient.ApplyMatches(text, LanguageToolClient.ParseMatches(json), o ?? new LanguageToolOptions());

    [Theory]
    [InlineData("Привет, как дела?", "ru-RU")]
    [InlineData("Hello world", "en-US")]
    [InlineData("Привіт, як справи? Їжак", "uk-UA")]
    [InlineData("Купил iPhone вчера", "ru-RU")]
    public void DetectLanguage_ByLetters(string text, string expected) => Assert.Equal(expected, LanguageToolClient.DetectLanguage(text));

    [Fact] public void DetectLanguage_NoLetters_IsNull() => Assert.Null(LanguageToolClient.DetectLanguage("123 !?"));

    [Fact]
    public void Applies_FirstReplacement_ForEachMatch()
    {
        var json = Json(
            Match(0, 6, "MORFOLOGIK_RULE_RU_RU", "TYPOS", "misspelling", "привет", "превет"),
            Match(8, 4, "MORFOLOGIK_RULE_RU_RU", "TYPOS", "misspelling", "мира"));
        var (text, applied, _) = Run("превет, мирр", json);
        Assert.Equal("привет, мира", text);
        Assert.Equal(2, applied);
    }

    [Fact]
    public void Matches_WithoutReplacements_AreIgnored()
    {
        var (text, applied, skipped) = Run("текст", Json(Match(0, 5, "R", "GRAMMAR", "grammar")));
        Assert.Equal("текст", text);
        Assert.Equal(0, applied);
        Assert.Equal(0, skipped);
    }

    [Fact]
    public void StyleMatches_AreSkipped_UnlessAllowed()
    {
        var json = Json(Match(0, 5, "R", "STYLE", "style", "слово"));
        Assert.Equal("текст", Run("текст", json).Text);
        Assert.Equal("слово", Run("текст", json, new LanguageToolOptions { SkipStyle = false }).Text);
    }

    [Fact]
    public void IgnoredRules_AndIgnoredWords_AreSkipped()
    {
        var json = Json(Match(0, 3, "UPPERCASE_SENTENCE_START", "CASING", "typographical", "Vpn"));
        Assert.Equal("vpn", Run("vpn", json, new LanguageToolOptions { IgnoredRules = ["uppercase_sentence_start"] }).Text);
        Assert.Equal("vpn", Run("vpn", json, new LanguageToolOptions { IgnoredWords = ["VPN"] }).Text);
    }

    [Fact]
    public void ScriptMismatch_IsSkipped()
    {
        // английское слово в русском тексте не превращаем в русское
        var json = Json(Match(0, 6, "R", "TYPOS", "misspelling", "привет"));
        var (text, applied, skipped) = Run("iphone", json);
        Assert.Equal("iphone", text);
        Assert.Equal(0, applied);
        Assert.Equal(1, skipped);
    }

    [Fact]
    public void OverlappingMatches_OnlyFirstIsApplied()
    {
        var json = Json(
            Match(0, 9, "A", "GRAMMAR", "grammar", "в течение"),
            Match(2, 7, "B", "TYPOS", "misspelling", "xxx"));
        var (text, applied, skipped) = Run("в течении", json);
        Assert.Equal("в течение", text);
        Assert.Equal(1, applied);
        Assert.Equal(1, skipped);
    }

    [Fact]
    public void OutOfRangeMatch_IsSkipped()
    {
        var (text, _, skipped) = Run("abc", Json(Match(2, 10, "R", "TYPOS", "misspelling", "x")));
        Assert.Equal("abc", text);
        Assert.Equal(1, skipped);
    }

    [Fact] public void ParseMatches_WithoutMatchesField_ReturnsEmpty() =>
        Assert.Empty(LanguageToolClient.ParseMatches("{\"software\":{}}"));

    // ------------------------------------------------------------ HTTP через подставной обработчик

    private sealed class StubHandler : HttpMessageHandler
    {
        public HttpStatusCode Status = HttpStatusCode.OK;
        public string Body = "{\"matches\":[]}";
        public string? LastRequestBody;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            LastRequestBody = request.Content == null ? null : await request.Content.ReadAsStringAsync(ct);
            return new HttpResponseMessage(Status) { Content = new StringContent(Body, Encoding.UTF8, "application/json") };
        }
    }

    [Fact]
    public async Task CheckAsync_SendsTextAndLanguage_AndAppliesResult()
    {
        LanguageToolClient.ResetThrottle();
        var stub = new StubHandler { Body = Json(Match(0, 6, "R", "TYPOS", "misspelling", "привет")) };
        using var http = new HttpClient(stub);

        var r = await LanguageToolClient.CheckAsync("превет", new LanguageToolOptions(), http);

        Assert.Equal("привет", r.Text);
        Assert.Equal("ru-RU", r.Language);
        Assert.Contains("language=ru-RU", stub.LastRequestBody);
        Assert.Contains("text=", stub.LastRequestBody);
    }

    [Fact]
    public async Task CheckAsync_TooManyRequests_GivesFriendlyError()
    {
        LanguageToolClient.ResetThrottle();
        using var http = new HttpClient(new StubHandler { Status = HttpStatusCode.TooManyRequests, Body = "slow down" });
        var ex = await Assert.ThrowsAsync<LanguageToolException>(() => LanguageToolClient.CheckAsync("привет", new LanguageToolOptions(), http));
        Assert.Contains("лимит", ex.Message);
    }

    [Fact]
    public async Task CheckAsync_LocalThrottle_StopsAfterEighteenRequestsPerMinute()
    {
        LanguageToolClient.ResetThrottle();
        using var http = new HttpClient(new StubHandler());
        for (int i = 0; i < 18; i++) await LanguageToolClient.CheckAsync("привет", new LanguageToolOptions(), http);
        await Assert.ThrowsAsync<LanguageToolException>(() => LanguageToolClient.CheckAsync("привет", new LanguageToolOptions(), http));
        LanguageToolClient.ResetThrottle();
    }

    [Fact]
    public async Task CheckAsync_SelfHostedServer_IsNotThrottled()
    {
        LanguageToolClient.ResetThrottle();
        using var http = new HttpClient(new StubHandler());
        var o = new LanguageToolOptions { Url = "http://localhost:8081/v2/check" };
        for (int i = 0; i < 25; i++) await LanguageToolClient.CheckAsync("привет", o, http);
    }

    [Fact]
    public async Task CheckAsync_TextWithoutLetters_DoesNotCallServer()
    {
        var stub = new StubHandler();
        using var http = new HttpClient(stub);
        var r = await LanguageToolClient.CheckAsync("123 !?", new LanguageToolOptions(), http);
        Assert.Equal("123 !?", r.Text);
        Assert.Null(stub.LastRequestBody);
    }
}
