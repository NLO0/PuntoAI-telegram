using PuntoAI.Core.Ai;
using PuntoAI.Core.Diff;
using PuntoAI.Core.Input;
using Xunit;

namespace PuntoAI.Core.Tests;

public class DiffEngineTests
{
    [Fact]
    public void Punctuation_IsTwoSeparateChanges()
    {
        const string a = "Привет как дела", b = "Привет, как дела?";
        var parts = DiffEngine.Compute(a, b);
        Assert.Equal(2, DiffEngine.CountChanges(parts));
        Assert.Equal(b, DiffEngine.ApplyAll(parts));
        Assert.Equal(a, DiffEngine.Apply(parts, new[] { false, false }));
        Assert.Equal("Привет, как дела", DiffEngine.Apply(parts, new[] { true, false }));
    }

    [Fact]
    public void WordReplacement_IsOneChange()
    {
        var parts = DiffEngine.Compute("В течении недели", "В течение недели");
        var change = Assert.Single(parts.Where(p => p.Kind == DiffKind.Change));
        Assert.Equal("течении", change.Old);
        Assert.Equal("течение", change.New);
    }

    [Fact]
    public void IdenticalText_NoChanges()
    {
        var parts = DiffEngine.Compute("Всё хорошо.", "Всё хорошо.");
        Assert.Equal(0, DiffEngine.CountChanges(parts));
        Assert.Equal(0, DiffEngine.ChangeRatio(parts));
    }

    [Fact]
    public void Rewrite_HasHighRatio()
    {
        var parts = DiffEngine.Compute("один два три четыре", "пять шесть семь восемь");
        Assert.True(DiffEngine.ChangeRatio(parts) > 0.9);
    }
}

public class HotkeyGestureTests
{
    [Fact]
    public void Parses_CtrlAltG()
    {
        Assert.True(HotkeyGesture.TryParse("Ctrl+Alt+G", out var g));
        Assert.True(g.Ctrl && g.Alt && !g.Shift && !g.Win);
        Assert.Equal(0x47, g.Vk);
        Assert.Equal("Ctrl+Alt+G", g.ToString());
        Assert.True(g.Matches(0x47, true, true, false, false));
        Assert.False(g.Matches(0x47, true, false, false, false));
    }

    [Theory]
    [InlineData("Pause", 0x13, false)]
    [InlineData("Shift+Pause", 0x13, true)]
    [InlineData("F5", 0x74, false)]
    public void Parses_NamedKeys(string text, int vk, bool shift)
    {
        Assert.True(HotkeyGesture.TryParse(text, out var g));
        Assert.Equal(vk, g.Vk);
        Assert.Equal(shift, g.Shift);
    }

    [Theory]
    [InlineData("Ctrl+`", 0xC0, false)]
    [InlineData("Ctrl+~", 0xC0, false)]
    [InlineData("Ctrl+Shift+`", 0xC0, true)]
    [InlineData("Ctrl+Oemtilde", 0xC0, false)]
    [InlineData("Alt+/", 0xBF, false)]
    public void Parses_PunctuationKeys(string text, int vk, bool shift)
    {
        Assert.True(HotkeyGesture.TryParse(text, out var g));
        Assert.Equal(vk, g.Vk);
        Assert.Equal(shift, g.Shift);
        Assert.True(HotkeyGesture.TryParse(g.ToString(), out var again));   // ToString() должен разбираться обратно
        Assert.Equal(g, again);
    }

    [Theory] [InlineData("")] [InlineData("Ctrl+")] [InlineData("Ctrl+Foo")] [InlineData("G+H")]
    public void Rejects_Garbage(string text) => Assert.False(HotkeyGesture.TryParse(text, out _));
}

public class ResponseCleanerTests
{
    [Fact] public void StripsCodeFence() => Assert.Equal("Привет", ResponseCleaner.Clean("```\nПривет\n```", "Привет"));
    [Fact] public void StripsTextTags() => Assert.Equal("Привет", ResponseCleaner.Clean("<text>Привет</text>", "Привет"));
    [Fact] public void StripsThink() => Assert.Equal("Привет", ResponseCleaner.Clean("<think>хм</think>Привет", "Привет"));
    [Fact] public void KeepsOuterWhitespace() => Assert.Equal("  Привет\n", ResponseCleaner.Clean("Привет", "  Привет\n"));
}
