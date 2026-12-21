namespace PuntoAI.Core.Layout;

public sealed record SwitchDecision(bool ShouldSwitch, string Replacement, LayoutKind Target, string CoreKeys = "", string TailKeys = "")
{
    public static readonly SwitchDecision None = new(false, "", LayoutKind.Other);
}

/// <summary>
/// Решает, набрано ли слово в «не той» раскладке, по словарям:
/// 1) если слово в том виде, как оно набрано, — нормальное слово своего языка, оно не трогается;
/// 2) если нет, а после смены раскладки получается уверенно известное слово — переключаем.
/// </summary>
public sealed class WordDetector
{
    public const int MinLetters = 3;

    private readonly HashSet<string> _ignored;
    private readonly WordDictionary _dict;

    public WordDetector(IEnumerable<string>? ignored = null, WordDictionary? dictionary = null)
    {
        _dict = dictionary ?? WordDictionary.Default;
        var words = (ignored ?? Enumerable.Empty<string>())
            .Select(w => w.Trim().ToLowerInvariant())
            .Where(w => w.Length > 0);
        _ignored = new HashSet<string>(words, StringComparer.Ordinal);
    }

    /// <param name="latinKeys">Слово как последовательность символов EN-раскладки (по физическим клавишам).</param>
    /// <param name="current">Раскладка, в которой слово было набрано.</param>
    public SwitchDecision Analyze(string latinKeys, LayoutKind current)
    {
        if (current == LayoutKind.Other) return SwitchDecision.None;
        bool toRussian = current == LayoutKind.English;

        var best = SwitchDecision.None;
        int bestRank = int.MaxValue;

        foreach (var (core, tail) in Candidates(latinKeys))
        {
            if (CountAsciiLetters(core) < MinLetters) continue;
            if (_ignored.Contains(core.ToLowerInvariant())) continue;

            string ru = LayoutMap.EnToRu(core);
            string screen = toRussian ? core : ru;   // как слово выглядит сейчас
            string target = toRussian ? ru : core;   // как оно будет выглядеть после смены

            if (_dict.IsKnown(screen, russian: !toRussian)) continue; // уже нормальное слово — не трогаем

            int rank = _dict.CommonRank(target, russian: toRussian);
            if (rank < 0 || rank >= bestRank) continue;

            bestRank = rank;
            best = new SwitchDecision(true, target + tail, toRussian ? LayoutKind.Russian : LayoutKind.English, core, tail);
        }
        return best;
    }

    /// <summary>
    /// Варианты разбора: слово целиком и слово без хвостовых «,» и «.» (знаки препинания или буквы б/ю).
    /// Из подходящих побеждает более частотное слово.
    /// </summary>
    private static IEnumerable<(string Core, string Tail)> Candidates(string keys)
    {
        yield return (keys, "");
        var split = SplitTail(keys);
        if (split.Tail.Length > 0) yield return split;
    }

    /// <summary>Отделяет хвостовые «,» и «.», если слово остаётся достаточно длинным.</summary>
    public static (string Core, string Tail) SplitTail(string keys)
    {
        int end = keys.Length;
        while (end > 0 && (keys[end - 1] == ',' || keys[end - 1] == '.')) end--;
        if (end == keys.Length || CountAsciiLetters(keys[..end]) < MinLetters) return (keys, "");
        return (keys[..end], keys[end..]);
    }

    private static int CountAsciiLetters(string s)
    {
        int n = 0;
        foreach (var c in s) if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')) n++;
        return n;
    }
}
