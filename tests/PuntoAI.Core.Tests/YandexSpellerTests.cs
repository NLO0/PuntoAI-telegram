using System.Net;
using System.Text;
using PuntoAI.Core.Spelling;
using Xunit;

namespace PuntoAI.Core.Tests;

public class YandexSpellerTests
{
    // Пример из документации Яндекс Спеллера: «синхрафазатрон в дубне».
    private const string DocSample =
        "[{\"code\":1,\"pos\":0,\"row\":0,\"col\":0,\"len\":14,\"word\":\"синхрафазатрон\",\"s\":[\"синхрофазотрон\"]}," +
        "{\"code\":3,\"pos\":17,\"row\":0,\"col\":17,\"len\":5,\"word\":\"дубне\",\"s\":[\"Дубне\"]}]";

    private static (string Text, int Applied, int Skipped, bool Incomplete) Run(string text, string json, YandexSpellerOptions? o = null) =>
        YandexSpellerClient.ApplyErrors(text, YandexSpellerClient.ParseErrors(json), o ?? new YandexSpellerOptions());

    [Fact]
    public void Applies_FirstSuggestion_ForUnknownWordAndCapitalization()
    {
        var (text, applied, _, _) = Run("синхрафазатрон в дубне", DocSample);
        Assert.Equal("синхрофазотрон в Дубне", text);
        Assert.Equal(2, applied);
    }

    [Fact]
    public void RepeatWords_AndErrorsWithoutSuggestions_AreLeftAlone()
    {
        var json = "[{\"code\":2,\"pos\":5,\"len\":2,\"word\":\"на\",\"s\":[]},{\"code\":1,\"pos\":0,\"len\":4,\"word\":\"хрен\",\"s\":[]}]";
        var (text, applied, skipped, _) = Run("хрен на на", json);
        Assert.Equal("хрен на на", text);
        Assert.Equal(0, applied);
        Assert.Equal(0, skipped);
    }

    [Fact]
    public void TooManyErrors_MarksResultIncomplete()
    {
        var (text, _, _, incomplete) = Run("abc", "[{\"code\":4,\"pos\":0,\"len\":3,\"word\":\"abc\",\"s\":[]}]");
        Assert.Equal("abc", text);
        Assert.True(incomplete);
    }

    [Fact]
    public void IgnoredWords_AreSkipped()
    {
        var json = "[{\"code\":1,\"pos\":0,\"len\":3,\"word\":\"впн\",\"s\":[\"ВПК\"]}]";
        Assert.Equal("впн", Run("впн", json, new YandexSpellerOptions { IgnoredWords = ["ВПН"] }).Text);
    }

    [Fact]
    public void ScriptMismatch_IsSkipped()
    {
        var json = "[{\"code\":1,\"pos\":0,\"len\":6,\"word\":\"iphone\",\"s\":[\"айфон\"]}]";
        var (text, applied, skipped, _) = Run("iphone", json);
        Assert.Equal("iphone", text);
        Assert.Equal(0, applied);
        Assert.Equal(1, skipped);
    }

    [Fact]
    public void ShiftedPosition_AfterEmoji_IsRecoveredByWordSearch()
    {
        // эмодзи занимает 2 символа UTF-16, но 1 символ Юникода: позиция в ответе на единицу меньше
        var json = "[{\"code\":1,\"pos\":2,\"len\":6,\"word\":\"превет\",\"s\":[\"привет\"]}]";
        Assert.Equal("😀 привет", Run("😀 превет", json).Text);
    }

    [Fact]
    public void WordNotFoundNearPosition_IsSkipped()
    {
        var json = "[{\"code\":1,\"pos\":0,\"len\":6,\"word\":\"превет\",\"s\":[\"привет\"]}]";
        var (text, applied, skipped, _) = Run("совсем другой текст", json);
        Assert.Equal("совсем другой текст", text);
        Assert.Equal(0, applied);
        Assert.Equal(1, skipped);
    }

    [Fact] public void ParseErrors_NotAnArray_Throws() =>
        Assert.ThrowsAny<System.Text.Json.JsonException>(() => YandexSpellerClient.ParseErrors("{\"error\":1}"));

    [Theory]
    [InlineData("auto", "Привет, мир", "ru,en")]
    [InlineData("auto", "Привіт, як справи", "uk,en")]
    [InlineData("auto", "hello world", "en")]
    [InlineData("ru-RU", "hello", "ru,en")]
    [InlineData("uk-UA", "hello", "uk,en")]
    [InlineData("en-GB", "Привет", "en")]
    public void ResolveLanguages(string setting, string text, string expected) =>
        Assert.Equal(expected, YandexSpellerClient.ResolveLanguages(setting, text));

    [Fact] public void ResolveLanguages_NoLetters_IsNull() => Assert.Null(YandexSpellerClient.ResolveLanguages("auto", "123 !?"));

    // ------------------------------------------------------------ HTTP через подставной обработчик

    private sealed class StubHandler : HttpMessageHandler
    {
        public HttpStatusCode Status = HttpStatusCode.OK;
        public string Body = "[]";
        public string? LastRequestBody;
        public int Calls;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            LastRequestBody = request.Content == null ? null : await request.Content.ReadAsStringAsync(ct);
            return new HttpResponseMessage(Status) { Content = new StringContent(Body, Encoding.UTF8, "application/json") };
        }
    }

    [Fact]
    public async Task CheckAsync_SendsParameters_AndAppliesResult()
    {
        var stub = new StubHandler { Body = DocSample };
        using var http = new HttpClient(stub);

        var r = await YandexSpellerClient.CheckAsync("синхрафазатрон в дубне", new YandexSpellerOptions(), http);

        Assert.Equal("синхрофазотрон в Дубне", r.Text);
        Assert.Equal("ru,en", r.Language);
        Assert.Equal("", r.Note);
        Assert.Contains("lang=ru%2Cen", stub.LastRequestBody);
        Assert.Contains("options=6", stub.LastRequestBody);
        Assert.Contains("text=", stub.LastRequestBody);
    }

    [Fact]
    public async Task CheckAsync_TooManyErrors_AddsNote()
    {
        using var http = new HttpClient(new StubHandler { Body = "[{\"code\":4,\"pos\":0,\"len\":3,\"word\":\"abc\",\"s\":[]}]" });
        var r = await YandexSpellerClient.CheckAsync("abc", new YandexSpellerOptions(), http);
        Assert.Contains("слишком много ошибок", r.Note);
    }

    [Fact]
    public async Task CheckAsync_HttpError_GivesFriendlyError()
    {
        using var http = new HttpClient(new StubHandler { Status = HttpStatusCode.InternalServerError, Body = "oops" });
        var ex = await Assert.ThrowsAsync<YandexSpellerException>(() => YandexSpellerClient.CheckAsync("привет", new YandexSpellerOptions(), http));
        Assert.Contains("500", ex.Message);
    }

    [Fact]
    public async Task CheckAsync_UnexpectedJson_GivesFriendlyError()
    {
        using var http = new HttpClient(new StubHandler { Body = "{\"x\":1}" });
        var ex = await Assert.ThrowsAsync<YandexSpellerException>(() => YandexSpellerClient.CheckAsync("привет", new YandexSpellerOptions(), http));
        Assert.Contains("неожиданном формате", ex.Message);
    }

    [Fact]
    public async Task CheckAsync_TooLongText_DoesNotCallServer()
    {
        var stub = new StubHandler();
        using var http = new HttpClient(stub);
        await Assert.ThrowsAsync<YandexSpellerException>(() =>
            YandexSpellerClient.CheckAsync(new string('а', YandexSpellerClient.MaxRequestChars + 1), new YandexSpellerOptions(), http));
        Assert.Equal(0, stub.Calls);
    }

    [Fact]
    public async Task CheckAsync_TextWithoutLetters_DoesNotCallServer()
    {
        var stub = new StubHandler();
        using var http = new HttpClient(stub);
        var r = await YandexSpellerClient.CheckAsync("123 !?", new YandexSpellerOptions(), http);
        Assert.Equal("123 !?", r.Text);
        Assert.Equal(0, stub.Calls);
    }
}
