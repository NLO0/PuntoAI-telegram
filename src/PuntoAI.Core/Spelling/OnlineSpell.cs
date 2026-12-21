namespace PuntoAI.Core.Spelling;

/// <summary>Какой онлайн-сервис проверки использовать по горячей клавише онлайн-проверки.</summary>
public enum OnlineSpellService
{
    /// <summary>LanguageTool: орфография, пунктуация, грамматика по правилам.</summary>
    LanguageTool,
    /// <summary>Яндекс Спеллер: только орфография, но с учётом контекста.</summary>
    YandexSpeller,
    /// <summary>ИИ-редактор Telegram, режим «Исправить».</summary>
    TelegramAi,
}

/// <summary>Результат онлайн-проверки: исправленный текст и сколько замечаний применено/отброшено.</summary>
/// <param name="Note">Пояснение для окна подтверждения (например, что проверена не вся часть текста); пусто, если нечего сказать.</param>
public sealed record OnlineCheckResult(string Text, int Applied, int Skipped, string Language, string Note = "");

/// <summary>Ошибка онлайн-сервиса проверки, текст которой можно показать пользователю как есть.</summary>
public abstract class OnlineSpellException : Exception
{
    protected OnlineSpellException(string message) : base(message) { }
}

internal static class SpellingHelpers
{
    /// <summary>Подсказка написана другим алфавитом (кириллица ↔ латиница), чем исходный текст.</summary>
    public static bool ScriptMismatch(string a, string b)
    {
        var (ac, al) = CountScripts(a);
        var (bc, bl) = CountScripts(b);
        if (ac + al == 0 || bc + bl == 0) return false; // только знаки препинания/пробелы
        return (ac > al) != (bc > bl);
    }

    private static (int Cyrillic, int Latin) CountScripts(string s)
    {
        int cyr = 0, lat = 0;
        foreach (char c in s)
        {
            if (c is >= '\u0400' and <= '\u04FF') cyr++;
            else if (char.IsLetter(c) && c < '\u0250') lat++;
        }
        return (cyr, lat);
    }

    public static bool HasUkrainianLetters(string text) =>
        text.IndexOfAny(['і', 'ї', 'є', 'ґ', 'І', 'Ї', 'Є', 'Ґ']) >= 0;
}
