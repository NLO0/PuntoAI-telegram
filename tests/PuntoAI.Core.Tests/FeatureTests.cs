using PuntoAI.Core.Clipboard;
using PuntoAI.Core.Layout;
using PuntoAI.Core.Spelling;
using PuntoAI.Core.Text;
using Xunit;

namespace PuntoAI.Core.Tests;

public class SpellFixerTests
{
    private readonly SpellFixer _f = new();

    [Theory]
    [InlineData("превет", "привет")]
    [InlineData("ощибка", "ошибка")]
    [InlineData("првиет", "привет")]
    [InlineData("пожалуста", "пожалуйста")]
    [InlineData("Превет, мир", "Привет, мир")]
    public void FixesObviousTypos(string input, string expected) => Assert.Equal(expected, _f.Fix(input));

    [Theory]
    [InlineData("Привет, как дела?")]
    [InlineData("hello world")]
    [InlineData("мой email: ivan@example.com и сайт github.com/user")]
    [InlineData("camelCaseWord и ВЕРХНИЙ")]
    public void CorrectOrSpecialText_IsUntouched(string input) => Assert.Equal(input, _f.Fix(input));

    [Fact] public void Punctuation_IsPreserved() => Assert.Equal("Привет!\n\nКак дела?", _f.Fix("Привет!\n\nКак дела?"));
}

public class CaseFixerTests
{
    [Fact] public void TwoInitialCaps_IsFixed()
    {
        var r = CaseFixer.Analyze(new[] { true, true, false, false, false, false }, capsOn: false, true, true);
        Assert.NotNull(r);
        Assert.Equal(new[] { true, false, false, false, false, false }, r!.Upper);
        Assert.False(r.ToggleCaps);
    }

    [Fact] public void StuckCaps_IsFixedAndToggled()
    {
        var r = CaseFixer.Analyze(new[] { false, true, true, true, true, true }, capsOn: true, true, true);
        Assert.NotNull(r);
        Assert.True(r!.ToggleCaps);
        Assert.True(r.Upper[0]);
        Assert.All(r.Upper.Skip(1), u => Assert.False(u));
    }

    [Fact] public void StuckCaps_RequiresCapsLockOn() =>
        Assert.Null(CaseFixer.Analyze(new[] { false, true, true, true }, capsOn: false, true, true));

    [Theory]
    [InlineData(new[] { true, false, false, false })]   // Привет
    [InlineData(new[] { true, true, true, true })]      // ПРИВЕТ
    [InlineData(new[] { false, false, false })]         // привет
    [InlineData(new[] { true, true })]                  // ПК (слишком коротко)
    public void NormalCasing_IsUntouched(bool[] upper) =>
        Assert.Null(CaseFixer.Analyze(upper, capsOn: false, true, true));
}

public class TextToolsTests
{
    [Fact] public void Upper_Lower() { Assert.Equal("ПРИВЕТ", TextTools.Apply(TextOp.Upper, "привет")); Assert.Equal("привет", TextTools.Apply(TextOp.Lower, "ПРИВЕТ")); }
    [Fact] public void Sentence() => Assert.Equal("Привет. Как дела? Хорошо 3.5 кг", TextTools.SentenceCase("пРИВЕТ. как ДЕЛА? хорошо 3.5 КГ"));
    [Fact] public void Title() => Assert.Equal("Привет Мир Don't", TextTools.TitleCase("привет мИР don't"));
    [Fact] public void Invert() => Assert.Equal("пРИВЕТ", TextTools.InvertCase("Привет"));

    [Fact] public void CollapseSpaces() => Assert.Equal("а б\nв г", TextTools.CollapseSpaces("  а   б \r\n в\t\tг  ").Replace("\r\n", "\n"));
    [Fact] public void JoinLines() => Assert.Equal("а б в", TextTools.JoinLines("а\r\nб\n  в"));
    [Fact] public void RemoveEmptyLines() => Assert.Equal("а\nб\nв", TextTools.RemoveEmptyLines("а\n\n\nб\n \nв").Replace("\r\n", "\n"));

    [Theory]
    [InlineData("Привет", "Privet")]
    [InlineData("Щука", "Shchuka")]
    [InlineData("Жуков", "Zhukov")]
    [InlineData("ПРИВЕТ", "PRIVET")]
    public void Translit_RuToLat(string ru, string lat) => Assert.Equal(lat, TextTools.RuToLat(ru));

    [Theory]
    [InlineData("Privet", "Привет")]
    [InlineData("shchuka", "щука")]
    [InlineData("Zhukov", "Жуков")]
    public void Translit_LatToRu(string lat, string ru) => Assert.Equal(ru, TextTools.LatToRu(lat));
}

public class ClipHistoryTests
{
    private static readonly DateTime T0 = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    [Fact] public void NewestFirst_AndDuplicatesMoveToTop()
    {
        var h = new ClipHistory();
        h.AddText("a", "", T0); h.AddText("b", "", T0.AddMinutes(1)); h.AddText("a", "", T0.AddMinutes(2));
        Assert.Equal(new[] { "a", "b" }, h.Items.Select(i => i.Text));
    }

    [Fact] public void Limit_EvictsOldestUnpinned()
    {
        var h = new ClipHistory { Limit = 3 };
        var first = h.AddText("1", "", T0).Item;
        first.Pinned = true;
        h.AddText("2", "", T0.AddMinutes(1)); h.AddText("3", "", T0.AddMinutes(2));
        var removed = h.AddText("4", "", T0.AddMinutes(3)).Removed;
        Assert.Equal(new[] { "2" }, removed.Select(i => i.Text));
        Assert.Contains(h.Items, i => i.Text == "1");
    }

    [Fact] public void Images_AreDeduplicatedByHash()
    {
        var h = new ClipHistory();
        h.AddImage("h1", "h1.dat", 10, 10, "", T0);
        h.AddImage("h1", "h1.dat", 10, 10, "", T0.AddMinutes(1));
        Assert.Single(h.Items);
    }

    [Fact] public void Clear_KeepsPinnedWhenAsked()
    {
        var h = new ClipHistory();
        h.AddText("a", "", T0).Item.Pinned = true;
        h.AddText("b", "", T0.AddMinutes(1));
        var removed = h.Clear(keepPinned: true);
        Assert.Single(removed);
        Assert.Equal("a", Assert.Single(h.Items).Text);
    }

    [Fact] public void Templates_ExpandDates() =>
        Assert.Equal("01.02.2026 | 09:05 | 01.02.2026 09:05",
            TemplateExpander.Expand("{date} | {time} | {datetime}", new DateTime(2026, 2, 1, 9, 5, 0)));
}

public class ChangeGuardTests
{
    private static bool Safe(string o, string n) =>
        PuntoAI.Core.Spelling.ChangeGuard.IsSafe(new PuntoAI.Core.Diff.DiffPart(PuntoAI.Core.Diff.DiffKind.Change, o, n));

    [Theory]
    [InlineData("", ",")]
    [InlineData("", "?")]
    [InlineData("как", "как,")]
    [InlineData("привет", "Привет")]
    [InlineData("превет", "привет")]
    [InlineData("течении", "течение")]
    [InlineData("еще", "ещё")]
    public void SafeChanges(string o, string n) => Assert.True(Safe(o, n));

    [Theory]
    [InlineData("быстрый", "скорый")]     // подмена слова
    [InlineData("он", "она")]             // короткое настоящее слово
    [InlineData("кот", "кит")]
    [InlineData("привет", "hello")]       // перевод
    [InlineData("", "очень")]             // добавлено слово
    [InlineData("очень", "")]             // удалено слово
    [InlineData("тоесть", "то есть")]     // слово разделено
    [InlineData("2024", "2025")]          // цифры
    [InlineData("превет", "приветик")]    // неизвестное/слишком далёкое слово
    public void RiskyChanges(string o, string n) => Assert.False(Safe(o, n));
}

public class ConnectionTests
{
    [Fact] public void Ensure_MigratesCurrentFieldsIntoFirstConnection()
    {
        var s = new PuntoAI.Core.Settings.AppSettings { Provider = "Ollama (локально)", BaseUrl = "http://localhost:11434/v1", Model = "qwen2.5:3b" };
        s.EnsureConnections();
        var c = Assert.Single(s.Connections);
        Assert.Equal("Ollama (локально)", c.Name);
        Assert.Equal("qwen2.5:3b", c.Model);
        Assert.Equal(c.Id, s.ActiveConnectionId);
    }

    [Fact] public void Apply_CopiesConnectionIntoWorkingFields()
    {
        var s = new PuntoAI.Core.Settings.AppSettings();
        var a = new PuntoAI.Core.Settings.LlmConnection { Name = "A", BaseUrl = "https://a", Model = "m-a", ProxyUrl = "socks5://x", RaceModels = false, TimeoutSeconds = 90, ApiKeyProtected = "k" };
        var b = new PuntoAI.Core.Settings.LlmConnection { Name = "B", BaseUrl = "https://b", Model = "m-b" };
        s.Connections.AddRange(new[] { a, b });
        s.ActiveConnectionId = b.Id;
        s.EnsureConnections();                 // рабочие поля = активное подключение (B)
        Assert.Equal("m-b", s.Model);

        s.ApplyConnection(a);
        Assert.Equal(a.Id, s.ActiveConnectionId);
        Assert.Equal(("https://a", "m-a", "socks5://x", false, 90, "k"), (s.BaseUrl, s.Model, s.ProxyUrl, s.RaceModels, s.TimeoutSeconds, s.ApiKeyProtected));
    }

    [Fact] public void Ensure_FallsBackToFirstWhenActiveIsMissing()
    {
        var s = new PuntoAI.Core.Settings.AppSettings { ActiveConnectionId = "gone" };
        s.Connections.Add(new PuntoAI.Core.Settings.LlmConnection { Name = "A", Model = "m-a" });
        s.EnsureConnections();
        Assert.Equal(s.Connections[0].Id, s.ActiveConnectionId);
        Assert.Equal("m-a", s.Model);
    }

    [Fact] public void Clone_KeepsConnectionsIndependent()
    {
        var s = new PuntoAI.Core.Settings.AppSettings { Model = "m1" };
        s.EnsureConnections();
        var copy = s.Clone();
        copy.Connections[0].Model = "changed";
        Assert.Equal("m1", s.Connections[0].Model);
        Assert.Equal(s.ActiveConnectionId, copy.ActiveConnectionId);
    }
}
