using System.Text;
using System.Text.RegularExpressions;

namespace PuntoAI.Core.Diff;

public enum DiffKind { Equal, Change }

/// <summary>Кусок текста: либо неизменённый (Old == New), либо правка (Old → New, любая из сторон может быть пустой).</summary>
public sealed record DiffPart(DiffKind Kind, string Old, string New);

/// <summary>Пословный diff (LCS) между исходным и исправленным текстом.</summary>
public static class DiffEngine
{
    private static readonly Regex TokenRx = new(@"\s+|[\p{L}\p{N}_]+|[^\s\p{L}\p{N}_]", RegexOptions.Compiled);
    private const long MaxCells = 25_000_000;

    public static List<string> Tokenize(string s)
    {
        var list = new List<string>();
        foreach (Match m in TokenRx.Matches(s)) list.Add(m.Value);
        return list;
    }

    public static List<DiffPart> Compute(string original, string corrected)
    {
        var a = Tokenize(original);
        var b = Tokenize(corrected);

        int pre = 0;
        while (pre < a.Count && pre < b.Count && a[pre] == b[pre]) pre++;
        int suf = 0;
        while (suf < a.Count - pre && suf < b.Count - pre && a[a.Count - 1 - suf] == b[b.Count - 1 - suf]) suf++;
        int n = a.Count - pre - suf, m = b.Count - pre - suf;

        var parts = new List<DiffPart>();
        var eq = new StringBuilder();
        var del = new StringBuilder();
        var ins = new StringBuilder();
        for (int i = 0; i < pre; i++) eq.Append(a[i]);

        void FlushEq()
        {
            if (eq.Length == 0) return;
            var t = eq.ToString();
            parts.Add(new DiffPart(DiffKind.Equal, t, t));
            eq.Clear();
        }

        void FlushChange()
        {
            if (del.Length == 0 && ins.Length == 0) return;
            parts.Add(new DiffPart(DiffKind.Change, del.ToString(), ins.ToString()));
            del.Clear();
            ins.Clear();
        }

        if ((long)(n + 1) * (m + 1) > MaxCells)
        {
            // Слишком большой текст для LCS: показываем одну крупную правку.
            FlushEq();
            for (int i = 0; i < n; i++) del.Append(a[pre + i]);
            for (int j = 0; j < m; j++) ins.Append(b[pre + j]);
        }
        else
        {
            var dp = new int[n + 1, m + 1];
            for (int i = n - 1; i >= 0; i--)
                for (int j = m - 1; j >= 0; j--)
                    dp[i, j] = a[pre + i] == b[pre + j]
                        ? dp[i + 1, j + 1] + 1
                        : Math.Max(dp[i + 1, j], dp[i, j + 1]);

            int x = 0, y = 0;
            while (x < n || y < m)
            {
                if (x < n && y < m && a[pre + x] == b[pre + y])
                {
                    FlushChange();
                    eq.Append(a[pre + x]);
                    x++; y++;
                }
                else if (y >= m || (x < n && dp[x + 1, y] >= dp[x, y + 1]))
                {
                    FlushEq();
                    del.Append(a[pre + x]);
                    x++;
                }
                else
                {
                    FlushEq();
                    ins.Append(b[pre + y]);
                    y++;
                }
            }
        }

        FlushChange();
        for (int i = a.Count - suf; i < a.Count; i++) eq.Append(a[i]);
        FlushEq();
        return parts;
    }

    /// <summary>Собирает итоговый текст: для каждой правки по порядку берётся New (принята) или Old (отклонена).</summary>
    public static string Apply(IReadOnlyList<DiffPart> parts, IReadOnlyList<bool> accepted)
    {
        var sb = new StringBuilder();
        int k = 0;
        foreach (var p in parts)
        {
            if (p.Kind == DiffKind.Equal) { sb.Append(p.Old); continue; }
            sb.Append(k < accepted.Count && accepted[k] ? p.New : p.Old);
            k++;
        }
        return sb.ToString();
    }

    public static string ApplyAll(IReadOnlyList<DiffPart> parts) =>
        Apply(parts, Enumerable.Repeat(true, parts.Count).ToList());

    public static int CountChanges(IReadOnlyList<DiffPart> parts) =>
        parts.Count(p => p.Kind == DiffKind.Change);

    /// <summary>Какая доля слов исходного текста затронута правками (0..1). Нужна для предупреждения «модель изменила слишком много».</summary>
    public static double ChangeRatio(IReadOnlyList<DiffPart> parts)
    {
        int total = 0, changed = 0;
        foreach (var p in parts)
        {
            int o = CountTokens(p.Old), nw = CountTokens(p.New);
            total += o;
            if (p.Kind == DiffKind.Change) changed += Math.Max(o, nw);
        }
        return total == 0 ? 0 : Math.Min(1.0, (double)changed / total);
    }

    private static int CountTokens(string s)
    {
        int n = 0;
        foreach (Match m in TokenRx.Matches(s)) if (!char.IsWhiteSpace(m.Value[0])) n++;
        return n;
    }
}
