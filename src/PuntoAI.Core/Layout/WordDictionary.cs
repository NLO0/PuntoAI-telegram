using System.IO.Compression;
using System.Text;

namespace PuntoAI.Core.Layout;

/// <summary>
/// Словари частотных слов русского и английского языков (встроены в сборку, ~300 тыс. слов).
/// Позиция в списке = частотный ранг (0 — самое частое слово).
/// </summary>
public sealed class WordDictionary
{
    /// <summary>Короткие слова (до 4 букв) принимаются как «цель» переключения только из самых частых.</summary>
    public const int CoreRu = 60000;
    public const int CoreEn = 50000;
    /// <summary>С этой длины слова принимаются из всего словаря: случайные совпадения у длинных слов крайне редки.</summary>
    public const int FullListMinLength = 5;

    private readonly Lazy<Dictionary<string, int>> _ru;
    private readonly Lazy<Dictionary<string, int>> _en;

    public static WordDictionary Default { get; } = new(() => LoadResource("ru"), () => LoadResource("en"));

    public WordDictionary(Func<IEnumerable<string>> russian, Func<IEnumerable<string>> english)
    {
        _ru = new Lazy<Dictionary<string, int>>(() => ToRanks(russian()));
        _en = new Lazy<Dictionary<string, int>>(() => ToRanks(english()));
    }

    /// <summary>Словари уже загружены (иначе первое обращение к ним заблокирует вызывающий поток на время загрузки).</summary>
    public static bool IsReady => Default._ru.IsValueCreated && Default._en.IsValueCreated;

    /// <summary>Загрузить словари заранее (в фоне), чтобы первое слово не тормозило.</summary>
    public static void Preload()
    {
        _ = Default._ru.Value;
        _ = Default._en.Value;
    }

    /// <summary>Есть ли слово в словаре вообще (любой частоты).</summary>
    public bool IsKnown(string word, bool russian) => Rank(word, russian) >= 0;

    /// <summary>
    /// Ранг слова, если его можно считать «уверенным совпадением» для автопереключения; иначе -1.
    /// </summary>
    public int CommonRank(string word, bool russian)
    {
        int rank = Rank(word, russian);
        if (rank < 0) return -1;
        int core = russian ? CoreRu : CoreEn;
        return rank < core || word.Length >= FullListMinLength ? rank : -1;
    }

    /// <summary>Частотный ранг слова (слово уже в нижнем регистре) или -1, если слова нет в словаре.</summary>
    public int GetRank(string lowerWord, bool russian) =>
        lowerWord.Length == 0 ? -1 : ((russian ? _ru : _en).Value.TryGetValue(lowerWord, out var r) ? r : -1);

    private int Rank(string word, bool russian)
    {
        if (word.Length == 0) return -1;
        var map = (russian ? _ru : _en).Value;
        return map.TryGetValue(word.ToLowerInvariant(), out var r) ? r : -1;
    }

    private static Dictionary<string, int> ToRanks(IEnumerable<string> words)
    {
        var d = new Dictionary<string, int>(StringComparer.Ordinal);
        int i = 0;
        foreach (var w in words) d.TryAdd(w, i++);
        return d;
    }

    private static List<string> LoadResource(string lang)
    {
        var name = $"PuntoAI.Core.Data.{lang}.txt.gz";
        using var stream = typeof(WordDictionary).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException("Не найден встроенный словарь " + name);
        using var gz = new GZipStream(stream, CompressionMode.Decompress);
        using var reader = new StreamReader(gz, Encoding.UTF8);
        var list = new List<string>(160_000);
        string? line;
        while ((line = reader.ReadLine()) != null)
            if (line.Length > 0) list.Add(line);
        return list;
    }
}
