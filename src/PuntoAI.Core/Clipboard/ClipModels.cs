namespace PuntoAI.Core.Clipboard;

public enum ClipKind { Text, Image }

public sealed class ClipItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public ClipKind Kind { get; set; }
    public string Text { get; set; } = "";
    /// <summary>Для изображений: имя файла в папке clip-images и хэш содержимого.</summary>
    public string? ImageFile { get; set; }
    public string? Hash { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public string Source { get; set; } = "";
    public bool Pinned { get; set; }
}

public sealed class ClipTemplate
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Text { get; set; } = "";
    /// <summary>Например "Ctrl+1" или "Ctrl+Q". Работает только пока окно буфера обмена активно.</summary>
    public string Hotkey { get; set; } = "";
}

/// <summary>Подстановки в шаблонах: {date}, {time}, {datetime}.</summary>
public static class TemplateExpander
{
    public static string Expand(string text, DateTime now) => text
        .Replace("{datetime}", now.ToString("dd.MM.yyyy HH:mm"), StringComparison.OrdinalIgnoreCase)
        .Replace("{date}", now.ToString("dd.MM.yyyy"), StringComparison.OrdinalIgnoreCase)
        .Replace("{time}", now.ToString("HH:mm"), StringComparison.OrdinalIgnoreCase);
}

/// <summary>История буфера обмена: новые элементы сверху, без дублей, лимит размера (закреплённые не вытесняются).</summary>
public sealed class ClipHistory
{
    public List<ClipItem> Items { get; } = new();
    public int Limit { get; set; } = 500;

    public ClipHistory(IEnumerable<ClipItem>? items = null)
    {
        if (items != null) Items.AddRange(items.OrderByDescending(i => i.CreatedUtc));
    }

    /// <summary>Добавляет текст. Возвращает элемент и список вытесненных (чтобы удалить их файлы).</summary>
    public (ClipItem Item, List<ClipItem> Removed) AddText(string text, string source, DateTime nowUtc)
    {
        var existing = Items.FirstOrDefault(i => i.Kind == ClipKind.Text && i.Text == text);
        if (existing != null) return (Promote(existing, nowUtc), new List<ClipItem>());

        var item = new ClipItem { Kind = ClipKind.Text, Text = text, Source = source, CreatedUtc = nowUtc };
        Items.Insert(0, item);
        return (item, Trim());
    }

    public ClipItem? FindImage(string hash) =>
        Items.FirstOrDefault(i => i.Kind == ClipKind.Image && i.Hash == hash);

    public (ClipItem Item, List<ClipItem> Removed) AddImage(string hash, string file, int width, int height, string source, DateTime nowUtc)
    {
        var existing = FindImage(hash);
        if (existing != null) return (Promote(existing, nowUtc), new List<ClipItem>());

        var item = new ClipItem
        {
            Kind = ClipKind.Image, Hash = hash, ImageFile = file, Width = width, Height = height,
            Source = source, CreatedUtc = nowUtc,
        };
        Items.Insert(0, item);
        return (item, Trim());
    }

    /// <summary>Поднимает элемент в начало списка (например, после вставки из истории).</summary>
    public ClipItem Promote(ClipItem item, DateTime nowUtc)
    {
        Items.Remove(item);
        item.CreatedUtc = nowUtc;
        Items.Insert(0, item);
        return item;
    }

    public void Remove(ClipItem item) => Items.Remove(item);

    /// <summary>Очищает историю; возвращает удалённые элементы.</summary>
    public List<ClipItem> Clear(bool keepPinned)
    {
        var removed = Items.Where(i => !(keepPinned && i.Pinned)).ToList();
        foreach (var r in removed) Items.Remove(r);
        return removed;
    }

    private List<ClipItem> Trim()
    {
        var removed = new List<ClipItem>();
        while (Items.Count > Limit)
        {
            var victim = Items.LastOrDefault(i => !i.Pinned);
            if (victim == null) break;
            Items.Remove(victim);
            removed.Add(victim);
        }
        return removed;
    }
}
