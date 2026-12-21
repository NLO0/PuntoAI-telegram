using System.Text;
using System.Text.RegularExpressions;

namespace PuntoAI.Core.Text;

public enum TextOp
{
    Upper, Lower, Sentence, Title, Invert,
    TranslitRuToLat, TranslitLatToRu,
    CollapseSpaces, JoinLines, RemoveEmptyLines,
}

/// <summary>Операции над выделенным текстом.</summary>
public static class TextTools
{
    public static string Apply(TextOp op, string text) => op switch
    {
        TextOp.Upper => text.ToUpperInvariant(),
        TextOp.Lower => text.ToLowerInvariant(),
        TextOp.Sentence => SentenceCase(text),
        TextOp.Title => TitleCase(text),
        TextOp.Invert => InvertCase(text),
        TextOp.TranslitRuToLat => RuToLat(text),
        TextOp.TranslitLatToRu => LatToRu(text),
        TextOp.CollapseSpaces => CollapseSpaces(text),
        TextOp.JoinLines => JoinLines(text),
        TextOp.RemoveEmptyLines => RemoveEmptyLines(text),
        _ => text,
    };

    // ------------------------------------------------------------------ регистр

    /// <summary>Как в предложениях: первая буква предложения заглавная, остальные строчные.</summary>
    public static string SentenceCase(string text)
    {
        var sb = new StringBuilder(text.Length);
        bool capitalize = true;
        foreach (char c in text)
        {
            if (char.IsLetter(c))
            {
                sb.Append(capitalize ? char.ToUpperInvariant(c) : char.ToLowerInvariant(c));
                capitalize = false;
            }
            else
            {
                sb.Append(c);
                if (c is '.' or '!' or '?' or '…' or '\n') capitalize = true;
                else if (char.IsDigit(c)) capitalize = false;
            }
        }
        return sb.ToString();
    }

    /// <summary>Каждое Слово С Заглавной Буквы.</summary>
    public static string TitleCase(string text)
    {
        var sb = new StringBuilder(text.Length);
        bool startOfWord = true;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (char.IsLetter(c))
            {
                sb.Append(startOfWord ? char.ToUpperInvariant(c) : char.ToLowerInvariant(c));
                startOfWord = false;
            }
            else
            {
                sb.Append(c);
                bool apostropheInWord = (c == '\'' || c == '’') && i > 0 && char.IsLetter(text[i - 1])
                                        && i + 1 < text.Length && char.IsLetter(text[i + 1]);
                if (!apostropheInWord && !char.IsDigit(c)) startOfWord = true;
            }
        }
        return sb.ToString();
    }

    public static string InvertCase(string text)
    {
        var chars = text.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
            chars[i] = char.IsUpper(chars[i]) ? char.ToLowerInvariant(chars[i])
                     : char.IsLower(chars[i]) ? char.ToUpperInvariant(chars[i]) : chars[i];
        return new string(chars);
    }

    // ------------------------------------------------------------------ пробелы и строки

    /// <summary>Лишние пробелы и табуляции → один пробел; пробелы по краям строк убираются; переводы строк сохраняются.</summary>
    public static string CollapseSpaces(string text)
    {
        var s = Regex.Replace(text, @"[ \t\u00A0]+", " ");
        s = Regex.Replace(s, @"(?m)^ +| +(?=\r?$)", "");
        return s;
    }

    /// <summary>Все переводы строк → пробел (строки склеиваются в одну).</summary>
    public static string JoinLines(string text) =>
        Regex.Replace(text, @"[ \t]*\r?\n[ \t]*", " ").Trim();

    public static string RemoveEmptyLines(string text) =>
        Regex.Replace(text, @"(\r?\n)([ \t]*\r?\n)+", "$1").TrimStart('\r', '\n');

    // ------------------------------------------------------------------ транслитерация

    private static readonly Dictionary<char, string> RuLat = new()
    {
        ['а'] = "a", ['б'] = "b", ['в'] = "v", ['г'] = "g", ['д'] = "d", ['е'] = "e", ['ё'] = "yo", ['ж'] = "zh",
        ['з'] = "z", ['и'] = "i", ['й'] = "y", ['к'] = "k", ['л'] = "l", ['м'] = "m", ['н'] = "n", ['о'] = "o",
        ['п'] = "p", ['р'] = "r", ['с'] = "s", ['т'] = "t", ['у'] = "u", ['ф'] = "f", ['х'] = "kh", ['ц'] = "ts",
        ['ч'] = "ch", ['ш'] = "sh", ['щ'] = "shch", ['ъ'] = "", ['ы'] = "y", ['ь'] = "", ['э'] = "e", ['ю'] = "yu",
        ['я'] = "ya",
    };

    // Порядок важен: сначала длинные сочетания.
    private static readonly (string Lat, string Ru)[] LatRu =
    {
        ("shch", "щ"), ("yo", "ё"), ("zh", "ж"), ("kh", "х"), ("ts", "ц"), ("ch", "ч"), ("sh", "ш"),
        ("yu", "ю"), ("ya", "я"), ("ye", "е"),
        ("a", "а"), ("b", "б"), ("c", "к"), ("d", "д"), ("e", "е"), ("f", "ф"), ("g", "г"), ("h", "х"), ("i", "и"),
        ("j", "й"), ("k", "к"), ("l", "л"), ("m", "м"), ("n", "н"), ("o", "о"), ("p", "п"), ("q", "к"), ("r", "р"),
        ("s", "с"), ("t", "т"), ("u", "у"), ("v", "в"), ("w", "в"), ("x", "кс"), ("y", "ы"), ("z", "з"),
    };

    public static string RuToLat(string text)
    {
        var sb = new StringBuilder(text.Length * 2);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            char lower = char.ToLowerInvariant(c);
            if (!RuLat.TryGetValue(lower, out var lat)) { sb.Append(c); continue; }
            if (!char.IsUpper(c) || lat.Length == 0) { sb.Append(lat); continue; }

            bool nextUpper = i + 1 < text.Length && char.IsUpper(text[i + 1]);
            if (lat.Length == 1 || nextUpper) sb.Append(lat.ToUpperInvariant());
            else sb.Append(char.ToUpperInvariant(lat[0])).Append(lat, 1, lat.Length - 1);
        }
        return sb.ToString();
    }

    public static string LatToRu(string text)
    {
        var sb = new StringBuilder(text.Length);
        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z'))) { sb.Append(c); i++; continue; }

            string? ru = null;
            int len = 1;
            foreach (var (lat, r) in LatRu)
            {
                if (i + lat.Length > text.Length) continue;
                if (!string.Equals(text.Substring(i, lat.Length), lat, StringComparison.OrdinalIgnoreCase)) continue;
                ru = r;
                len = lat.Length;
                break;
            }
            ru ??= c.ToString();

            // «c» перед e/i/y — это «ц» (city, center)
            if (ru == "к" && char.ToLowerInvariant(c) == 'c' && i + 1 < text.Length && "eiy".Contains(char.ToLowerInvariant(text[i + 1]))) ru = "ц";

            bool upper = char.IsUpper(c);
            bool wholeUpper = upper && len > 1 && text.Substring(i, len).All(char.IsUpper);
            sb.Append(upper ? (wholeUpper ? ru.ToUpperInvariant() : char.ToUpperInvariant(ru[0]) + ru[1..]) : ru);
            i += len;
        }
        return sb.ToString();
    }
}
