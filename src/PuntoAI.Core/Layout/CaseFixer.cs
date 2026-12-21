namespace PuntoAI.Core.Layout;

public sealed record CaseFixResult(bool[] Upper, bool ToggleCaps);

/// <summary>Исправление «ПРивет» (две заглавные в начале) и случайно включённого CapsLock («pРИВЕТ»).</summary>
public static class CaseFixer
{
    public const int MinLetters = 3;

    /// <param name="upper">Для каждой буквы слова: набрана ли она заглавной (как видит пользователь).</param>
    /// <param name="capsOn">Включён ли сейчас CapsLock.</param>
    /// <returns>Новый шаблон регистра или null, если слово править не нужно.</returns>
    public static CaseFixResult? Analyze(IReadOnlyList<bool> upper, bool capsOn, bool fixTwoInitial, bool fixStuckCaps)
    {
        int n = upper.Count;
        if (n < MinLetters) return null;

        // ПРивет -> Привет
        if (fixTwoInitial && upper[0] && upper[1] && Enumerable.Range(2, n - 2).All(i => !upper[i]))
            return new CaseFixResult(Capitalized(n), ToggleCaps: false);

        // pРИВЕТ при включённом CapsLock (Shift нажат на первой букве) -> Привет, CapsLock выключаем
        if (fixStuckCaps && capsOn && !upper[0] && Enumerable.Range(1, n - 1).All(i => upper[i]))
            return new CaseFixResult(Capitalized(n), ToggleCaps: true);

        return null;
    }

    private static bool[] Capitalized(int n)
    {
        var r = new bool[n];
        r[0] = true;
        return r;
    }
}
