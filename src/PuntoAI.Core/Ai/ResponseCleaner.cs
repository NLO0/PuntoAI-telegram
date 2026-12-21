using System.Text.RegularExpressions;

namespace PuntoAI.Core.Ai;

/// <summary>Убирает обёртки, которые модели добавляют вокруг ответа (think-блоки, ```, &lt;text&gt;).</summary>
public static class ResponseCleaner
{
    public static string Clean(string raw, string original)
    {
        var s = Regex.Replace(raw ?? "", @"<think>.*?</think>", "", RegexOptions.Singleline | RegexOptions.IgnoreCase).Trim();

        if (!original.Contains("```"))
        {
            var fence = Regex.Match(s, @"^```[A-Za-z0-9_-]*\r?\n(.*?)\r?\n?```$", RegexOptions.Singleline);
            if (fence.Success) s = fence.Groups[1].Value.Trim();
        }

        if (s.StartsWith("<text>", StringComparison.OrdinalIgnoreCase)) s = s[6..];
        if (s.EndsWith("</text>", StringComparison.OrdinalIgnoreCase)) s = s[..^7];
        s = s.Trim();

        // Возвращаем исходные пробелы/переводы строк по краям, чтобы не «съедать» их при вставке.
        var lead = original[..(original.Length - original.TrimStart().Length)];
        var trail = original[original.TrimEnd().Length..];
        return lead + s + trail;
    }
}
