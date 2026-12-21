using System.Runtime.InteropServices;
using PuntoAI.Core.Clipboard;
using PuntoAI.Core.Settings;
using PuntoAI.Native;
using static PuntoAI.Native.NativeMethods;

namespace PuntoAI.Services;

/// <summary>Следит за буфером обмена (WM_CLIPBOARDUPDATE) и ведёт историю: текст и изображения.</summary>
internal sealed class ClipboardMonitor : NativeWindow, IDisposable
{
    private const int MaxTextChars = 200_000;
    private const long MaxImagePixels = 40_000_000;

    private readonly Func<AppSettings> _settings;
    private readonly System.Windows.Forms.Timer _saveTimer = new() { Interval = 2000 };
    private bool _listening;
    private bool _dirty;

    public ClipHistory History { get; }

    /// <summary>История изменилась (для обновления открытого окна).</summary>
    public event Action? Changed;

    public ClipboardMonitor(Func<AppSettings> settings)
    {
        _settings = settings;
        var s = settings();
        History = new ClipHistory(s.ClipboardPersist ? ClipStore.LoadHistory() : null) { Limit = Math.Max(20, s.ClipboardHistoryLimit) };

        // Окно только для сообщений — без видимого интерфейса.
        CreateHandle(new CreateParams { Parent = new IntPtr(-3) });
        _listening = AddClipboardFormatListener(Handle);
        if (!_listening) Log.Info("AddClipboardFormatListener failed");

        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); Flush(); };
    }

    public void ApplySettings(AppSettings s)
    {
        History.Limit = Math.Max(20, s.ClipboardHistoryLimit);
        if (!s.ClipboardPersist) ClipStore.DeleteHistoryFile();
        else MarkDirty();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_CLIPBOARDUPDATE)
        {
            try { OnClipboardChanged(); }
            catch (Exception ex) { Log.Error("clipboard-update", ex); }
        }
        base.WndProc(ref m);
    }

    private void OnClipboardChanged()
    {
        var s = _settings();
        if (!s.ClipboardEnabled || ClipboardService.IsInternalActive) return;

        var owner = ForegroundInfo.ProcessNameOf(GetClipboardOwner());
        if (owner != null && s.ClipboardIgnoredProcesses.Any(p =>
                string.Equals(p.Trim().Replace(".exe", "", StringComparison.OrdinalIgnoreCase), owner, StringComparison.OrdinalIgnoreCase)))
            return;

        IDataObject? data = null;
        for (int i = 0; i < 5 && data == null; i++)
        {
            try { data = Clipboard.GetDataObject(); }
            catch (ExternalException) { Thread.Sleep(30); } // буфер занят другим процессом
        }
        if (data == null) return;

        // Менеджеры паролей и сам Windows помечают конфиденциальные данные — их не записываем.
        if (data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing")) return;

        var now = DateTime.UtcNow;
        List<ClipItem> removed;
        if (data.GetDataPresent(DataFormats.UnicodeText) && data.GetData(DataFormats.UnicodeText) is string text)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > MaxTextChars) return;
            removed = History.AddText(text, owner ?? "", now).Removed;
        }
        else if (s.ClipboardSaveImages && data.GetDataPresent(DataFormats.Bitmap) && Clipboard.GetImage() is { } image)
        {
            using (image)
            {
                if ((long)image.Width * image.Height > MaxImagePixels) return;
                var (hash, file) = ClipStore.SaveImage(image);
                removed = History.AddImage(hash, file, image.Width, image.Height, owner ?? "", now).Removed;
            }
        }
        else
        {
            return;
        }

        DeleteFilesOf(removed);
        MarkDirty();
        Changed?.Invoke();
    }

    /// <summary>Поднять элемент в начало (после вставки из истории).</summary>
    public void Promote(ClipItem item)
    {
        History.Promote(item, DateTime.UtcNow);
        MarkDirty();
        Changed?.Invoke();
    }

    public void Remove(IEnumerable<ClipItem> items)
    {
        var list = items.ToList();
        foreach (var i in list) History.Remove(i);
        DeleteFilesOf(list);
        MarkDirty();
        Changed?.Invoke();
    }

    public void TogglePin(ClipItem item)
    {
        item.Pinned = !item.Pinned;
        MarkDirty();
        Changed?.Invoke();
    }

    public void Clear(bool keepPinned)
    {
        DeleteFilesOf(History.Clear(keepPinned));
        MarkDirty();
        Changed?.Invoke();
    }

    private static void DeleteFilesOf(IEnumerable<ClipItem> items)
    {
        foreach (var i in items) if (i.Kind == ClipKind.Image) ClipStore.DeleteImage(i.ImageFile);
    }

    private void MarkDirty()
    {
        _dirty = true;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    /// <summary>Сохранить историю на диск (если включено хранение).</summary>
    public void Flush()
    {
        if (!_dirty) return;
        _dirty = false;
        if (_settings().ClipboardPersist) ClipStore.SaveHistory(History.Items);
    }

    public void Dispose()
    {
        _saveTimer.Stop();
        _saveTimer.Dispose();
        Flush();
        if (_listening && Handle != IntPtr.Zero) RemoveClipboardFormatListener(Handle);
        DestroyHandle();
    }
}
