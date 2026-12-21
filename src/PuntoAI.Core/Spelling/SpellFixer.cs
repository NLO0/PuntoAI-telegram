using System.Text;
using System.Text.RegularExpressions;
using PuntoAI.Core.Layout;

namespace PuntoAI.Core.Spelling;

/// <summary>
/// Мгновенное офлайн-исправление очевидных опечаток по словарю: слова, которых нет в словаре (или редких слов,
/// у которых есть очень частотный «двойник» на одну правку), заменяются на ближайшее частое слово
/// (пропуск, лишняя/неверная буква, перестановка соседних букв).
/// Пунктуацию и грамматику не трогает — для этого есть AI-коррекция.
/// </summary>
public sealed class SpellFixer
{
    /// <summary>Слова частотнее этого ранга всегда считаются правильными.</summary>
    public const int SafeRank = 20000;
    /// <summary>Заменой могут быть только слова из первых N по частоте.</summary>
    public const int CandidateLimit = 100000;
    /// <summary>Известное слово заменяется, только если замена частотнее него минимум во столько раз (частые опечатки в словаре).</summary>
    public const double RareRatio = 50;
    /// <summary>Штраф за замену первой буквы: опечатки редко случаются в первой букве.</summary>
    public const int FirstLetterPenalty = 8;

    private const string RuAlphabet = "абвгдежзийклмнопрстуфхцчшщъыьэюяё";
    private const string EnAlphabet = "abcdefghijklmnopqrstuvwxyz'";

    private static readonly Regex WordRx = new(@"[A-Za-z]+(?:['’][A-Za-z]+)?|[А-Яа-яЁё]+", RegexOptions.Compiled);

    private readonly WordDictionary _dict;

    public SpellFixer(WordDictionary? dictionary = null) => _dict = dictionary ?? WordDictionary.Default;

    public string Fix(string text)
    {
        var sb = new StringBuilder(text.Length);
        int pos = 0;
        foreach (Match m in WordRx.Matches(text))
        {
            sb.Append(text, pos, m.Index - pos);
            sb.Append(ShouldSkip(text, m) ? m.Value : Correct(m.Value));
            pos = m.Index + m.Length;
        }
        sb.Append(text, pos, text.Length - pos);
        return sb.ToString();
    }

    /// <summary>Не трогаем URL, e-mail, пути, @упоминания, #хэштеги, слова с цифрами и camelCase.</summary>
    private static bool ShouldSkip(string text, Match m)
    {
        if (m.Index > 0)
        {
            char before = text[m.Index - 1];
            if (before is '@' or '#' or '/' or '\\' or '_' or '.' or ':' || char.IsDigit(before)) return true;
        }
        int end = m.Index + m.Length;
        if (end < text.Length)
        {
            char after = text[end];
            if (after is '@' or '_' or '/' or '\\' || char.IsDigit(after)) return true;
            if (after == '.' && end + 1 < text.Length && char.IsLetter(text[end + 1])) return true;
        }
        return false;
    }

    private string Correct(string word)
    {
        bool russian = word[0] >= '\u0400';
        if (word.Length < (russian ? 4 : 5)) return word;
        for (int i = 1; i < word.Length; i++) if (char.IsUpper(word[i])) return word; // ВЕРХНИЙ РЕГИСТР, camelCase

        string lower = word.ToLowerInvariant();
        int rank = _dict.GetRank(lower, russian);
        if (rank >= 0 && rank < SafeRank) return word;

        string? best = null;
        long bestScore = long.MaxValue;
        int bestRank = -1;
        foreach (var cand in Edits1(lower, russian ? RuAlphabet : EnAlphabet))
        {
            int cr = _dict.GetRank(cand, russian);
            if (cr < 0 || cr >= CandidateLimit) continue;
            long score = (long)cr * (cand[0] != lower[0] ? FirstLetterPenalty : 1);
            if (score < bestScore) { bestScore = score; best = cand; bestRank = cr; }
        }
        if (best == null) return word;
        if (rank >= 0 && !(bestRank < rank / RareRatio)) return word; // слово редкое, но настоящее

        return char.IsUpper(word[0]) ? char.ToUpperInvariant(best[0]) + best[1..] : best;
    }

    /// <summary>Все слова на расстоянии одной правки: пропуск, вставка, замена, перестановка соседних букв.</summary>
    private static IEnumerable<string> Edits1(string w, string alphabet)
    {
        for (int i = 0; i <= w.Length; i++)
        {
            if (i < w.Length) yield return w.Remove(i, 1);
            if (i < w.Length - 1) yield return w[..i] + w[i + 1] + w[i] + w[(i + 2)..];
            foreach (char c in alphabet)
            {
                if (i < w.Length && c != w[i]) yield return w[..i] + c + w[(i + 1)..];
                yield return w.Insert(i, c.ToString());
            }
        }
    }
}
