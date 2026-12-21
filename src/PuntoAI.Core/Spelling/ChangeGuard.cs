using System.Text.RegularExpressions;
using PuntoAI.Core.Diff;
using PuntoAI.Core.Layout;

namespace PuntoAI.Core.Spelling;

/// <summary>
/// «Предохранитель» для слабых моделей: решает, похожа ли правка на безопасную (знаки препинания, регистр,
/// опечатка в слове). Всё остальное — замена слова другим, добавление или удаление слов, смена языка, правка цифр —
/// считается рискованным: такая правка показывается, но по умолчанию не отмечается.
/// </summary>
public static class ChangeGuard
{
    private static readonly Regex WordRx = new(@"\p{L}+", RegexOptions.Compiled);
    private static readonly Regex DigitsRx = new(@"\d+", RegexOptions.Compiled);

    public static bool IsSafe(DiffPart change, WordDictionary? dictionary = null)
    {
        if (change.Kind != DiffKind.Change) return true;
        var dict = dictionary ?? WordDictionary.Default;

        // Цифры (даты, суммы, номера) менять нельзя.
        if (!Digits(change.Old).SequenceEqual(Digits(change.New))) return false;

        var oldWords = WordRx.Matches(change.Old).Select(m => m.Value).ToList();
        var newWords = WordRx.Matches(change.New).Select(m => m.Value).ToList();

        if (oldWords.Count == 0 && newWords.Count == 0) return true; // только знаки препинания и пробелы
        if (oldWords.Count != newWords.Count) return false;          // слова добавлены, удалены, склеены или разделены

        for (int i = 0; i < oldWords.Count; i++)
            if (!IsSafeWordChange(oldWords[i], newWords[i], dict)) return false;
        return true;
    }

    private static IEnumerable<string> Digits(string s) => DigitsRx.Matches(s).Select(m => m.Value);

    private static bool IsSafeWordChange(string oldWord, string newWord, WordDictionary dict)
    {
        if (oldWord == newWord) return true;
        if (string.Equals(oldWord, newWord, StringComparison.OrdinalIgnoreCase)) return true; // только регистр

        bool oldCyr = IsCyrillic(oldWord), newCyr = IsCyrillic(newWord);
        if (oldCyr != newCyr) return false; // перевод или смешение языков

        string lo = oldWord.ToLowerInvariant(), ln = newWord.ToLowerInvariant();
        if (lo.Replace('ё', 'е') == ln.Replace('ё', 'е')) return true; // только «е» ↔ «ё»
        if (!dict.IsKnown(ln, oldCyr)) return false;                 // «исправление» неизвестным словом — подозрительно
        if (Distance(lo, ln, limit: 2) > 2) return false;            // слишком большое изменение слова
        if (lo.Length <= 3 && dict.IsKnown(lo, oldCyr)) return false; // короткие настоящие слова (он→она, кот→кит) не подменяем
        return true;
    }

    private static bool IsCyrillic(string word) => word[0] >= '\u0400' && word[0] <= '\u04FF';

    /// <summary>Расстояние Левенштейна; возвращает limit+1, если оно заведомо больше limit.</summary>
    internal static int Distance(string a, string b, int limit)
    {
        if (Math.Abs(a.Length - b.Length) > limit) return limit + 1;
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) prev[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            int rowMin = cur[0];
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                cur[j] = Math.Min(Math.Min(prev[j] + 1, cur[j - 1] + 1), prev[j - 1] + cost);
                rowMin = Math.Min(rowMin, cur[j]);
            }
            if (rowMin > limit) return limit + 1;
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }
}
