using PuntoAI.Core.Layout;
using Xunit;

namespace PuntoAI.Core.Tests;

public class LayoutMapTests
{
    [Fact] public void EnToRu_Word() => Assert.Equal("привет", LayoutMap.EnToRu("ghbdtn"));
    [Fact] public void RuToEn_Word() => Assert.Equal("hello", LayoutMap.RuToEn("руддщ"));
    [Fact] public void Case_IsPreserved() => Assert.Equal("Тест", LayoutMap.EnToRu("Ntcn"));

    [Fact]
    public void RoundTrip_Letters()
    {
        const string s = "`qwertyuiop[]asdfghjkl;'zxcvbnm,./";
        Assert.Equal(s, LayoutMap.RuToEn(LayoutMap.EnToRu(s)));
    }

    [Fact] public void Direction_Detected()
    {
        Assert.Equal(ConversionDirection.ToEnglish, LayoutMap.DetectDirection("руддщ"));
        Assert.Equal(ConversionDirection.ToRussian, LayoutMap.DetectDirection("ghbdtn"));
    }

    [Fact] public void KeyChars_Letters()
    {
        Assert.True(KeyChars.TryGetLatin(0x47, false, false, out var c1)); Assert.Equal('g', c1);
        Assert.True(KeyChars.TryGetLatin(0x47, true, false, out var c2)); Assert.Equal('G', c2);
        Assert.True(KeyChars.TryGetLatin(0x47, true, true, out var c3)); Assert.Equal('g', c3);
        Assert.True(KeyChars.TryGetLatin(0xBC, false, false, out var c4)); Assert.Equal(',', c4);
        Assert.False(KeyChars.TryGetLatin(0x31, false, false, out _));
    }
}

public class KeyReplayTests
{
    [Theory]
    [InlineData('k', 0x4B, false)] [InlineData('K', 0x4B, true)]
    [InlineData(';', 0xBA, false)] [InlineData(':', 0xBA, true)]
    [InlineData('\'', 0xDE, false)] [InlineData('[', 0xDB, false)] [InlineData(',', 0xBC, false)]
    public void LatinChar_MapsToPhysicalKey(char c, int vk, bool shift)
    {
        Assert.True(KeyChars.TryGetKey(c, false, out var v, out var sh));
        Assert.Equal(vk, v);
        Assert.Equal(shift, sh);
    }

    [Fact] public void CapsLock_InvertsLetterShift()
    {
        Assert.True(KeyChars.TryGetKey('k', true, out _, out var lower)); Assert.True(lower);
        Assert.True(KeyChars.TryGetKey('K', true, out _, out var upper)); Assert.False(upper);
    }

    [Fact] public void RoundTrip_WithTryGetLatin()
    {
        foreach (var c in "abcxyzABCXYZ;'[],.`")
        {
            Assert.True(KeyChars.TryGetKey(c, false, out var vk, out var shift));
            Assert.True(KeyChars.TryGetLatin(vk, shift, false, out var back));
            Assert.Equal(c, back);
        }
    }

    [Fact] public void Punctuation_UsesSlashKeyInRussianLayout()
    {
        Assert.True(KeyChars.TryGetPunctuationKey('.', true, out var v1, out var s1)); Assert.Equal((0xBF, false), (v1, s1));
        Assert.True(KeyChars.TryGetPunctuationKey(',', true, out var v2, out var s2)); Assert.Equal((0xBF, true), (v2, s2));
        Assert.True(KeyChars.TryGetPunctuationKey(',', false, out var v3, out var s3)); Assert.Equal((0xBC, false), (v3, s3));
    }
}

public class WordDictionaryTests
{
    [Theory]
    [InlineData("еще", true)] [InlineData("лучше", true)] [InlineData("привет", true)] [InlineData("программа", true)]
    [InlineData("hello", false)] [InlineData("keyboard", false)]
    public void KnownWords_AreFound(string word, bool russian) =>
        Assert.True(WordDictionary.Default.IsKnown(word, russian));

    [Fact] public void Gibberish_IsUnknown()
    {
        Assert.False(WordDictionary.Default.IsKnown("kexit", false));
        Assert.False(WordDictionary.Default.IsKnown("руддщ", true));
    }
}

public class WordDetectorTests
{
    private readonly WordDetector _d = new(new[] { "http" });

    [Theory]
    [InlineData("ghbdtn", "привет")]
    [InlineData("kexit", "лучше")]
    [InlineData("ntcn", "тест")]
    [InlineData("rjvgm.nth", "компьютер")]
    [InlineData("Ghbdtn", "Привет")]
    public void RussianTypedInEnglishLayout_Switches(string keys, string expected)
    {
        var r = _d.Analyze(keys, LayoutKind.English);
        Assert.True(r.ShouldSwitch);
        Assert.Equal(expected, r.Replacement);
        Assert.Equal(LayoutKind.Russian, r.Target);
    }

    [Fact]
    public void EnglishTypedInRussianLayout_Switches()
    {
        var r = _d.Analyze("hello", LayoutKind.Russian);
        Assert.True(r.ShouldSwitch);
        Assert.Equal("hello", r.Replacement);
        Assert.Equal(LayoutKind.English, r.Target);
    }

    // «еще» в русской раскладке — это клавиши "tot"; раньше программа ошибочно меняла его на английское.
    [Theory]
    [InlineData("tot")] [InlineData("xnj")] [InlineData("rjulf")] [InlineData("nj;t")] [InlineData("ntgthm")]
    public void NormalRussianWords_AreNotTouched(string latinKeys) =>
        Assert.False(_d.Analyze(latinKeys, LayoutKind.Russian).ShouldSwitch);

    [Theory]
    [InlineData("hello")] [InlineData("world")] [InlineData("function")] [InlineData("keyboard")] [InlineData("window")] [InlineData("the")]
    public void NormalEnglishWords_AreNotTouched(string w) =>
        Assert.False(_d.Analyze(w, LayoutKind.English).ShouldSwitch);

    [Fact] public void ShortWords_Ignored() => Assert.False(_d.Analyze("ab", LayoutKind.English).ShouldSwitch);
    [Fact] public void IgnoredList_Respected() => Assert.False(new WordDetector(new[] { "ghbdtn" }).Analyze("ghbdtn", LayoutKind.English).ShouldSwitch);
    [Fact] public void OtherLayout_Ignored() => Assert.False(_d.Analyze("ghbdtn", LayoutKind.Other).ShouldSwitch);

    [Fact]
    public void TrailingComma_IsKeptAsPunctuation()
    {
        var r = _d.Analyze("ghbdtn,", LayoutKind.English);
        Assert.True(r.ShouldSwitch);
        Assert.Equal("привет,", r.Replacement);
    }

    [Fact]
    public void TrailingPeriod_IsKeptAsPunctuation()
    {
        var r = _d.Analyze("ntcn.", LayoutKind.English);
        Assert.True(r.ShouldSwitch);
        Assert.Equal("тест.", r.Replacement);
    }
}
