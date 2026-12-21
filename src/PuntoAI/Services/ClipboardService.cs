using System.Runtime.InteropServices;
using PuntoAI.Input;
using static PuntoAI.Native.NativeMethods;

namespace PuntoAI.Services;

internal readonly record struct CaptureResult(string? Text, bool SelectedLine);

/// <summary>
/// Получение выделенного текста (через Ctrl+C) и вставка результата (через Ctrl+V)
/// с сохранением и восстановлением прежнего содержимого буфера обмена.
/// Все методы нужно вызывать из UI-потока (STA).
/// </summary>
internal static class ClipboardService
{
    private static int _internalDepth;
    private static long _suppressUntil;

    /// <summary>
    /// Идёт (или только что закончилась) наша собственная операция с буфером обмена — монитор истории её не записывает.
    /// </summary>
    public static bool IsInternalActive => _internalDepth > 0 || Environment.TickCount64 < _suppressUntil;

    private sealed class InternalScope : IDisposable
    {
        public InternalScope() => _internalDepth++;

        public void Dispose()
        {
            _internalDepth--;
            _suppressUntil = Environment.TickCount64 + 800; // уведомления об изменении приходят с небольшой задержкой
        }
    }

    public static IDisposable Internal() => new InternalScope();

    public static async Task<CaptureResult> CaptureSelectionAsync(bool selectLineIfEmpty)
    {
        using var _ = Internal();
        var snapshot = ClipboardSnapshot.Take();
        try
        {
            var text = await CopyAsync();
            if (text != null) return new CaptureResult(text, false);
            if (!selectLineIfEmpty) return new CaptureResult(null, false);

            // Ничего не выделено: берём текст от начала строки до курсора.
            TextInjector.Chord(VK_SHIFT, VK_HOME);
            await Task.Delay(60);
            text = await CopyAsync();
            return new CaptureResult(text, text != null);
        }
        finally
        {
            snapshot.Restore();
        }
    }

    /// <summary>Вставляет текст через Ctrl+V и возвращает прежнее содержимое буфера обмена.</summary>
    public static async Task PasteAsync(string text)
    {
        using var _ = Internal();
        var snapshot = ClipboardSnapshot.Take();
        try
        {
            Clipboard.SetDataObject(new DataObject(DataFormats.UnicodeText, text), true, 10, 50);
            await Task.Delay(40);
            TextInjector.Chord(VK_CONTROL, 'V');
            await Task.Delay(300); // даём приложению время прочитать буфер, прежде чем его восстановить
        }
        finally
        {
            snapshot.Restore();
        }
    }

    /// <summary>Вставка из истории/шаблонов: выбранное содержимое остаётся в буфере обмена.</summary>
    public static async Task PasteKeepAsync(string? text, Image? image)
    {
        using var _ = Internal();
        SetClipboard(text, image);
        await Task.Delay(40);
        TextInjector.Chord(VK_CONTROL, 'V');
        await Task.Delay(250);
    }

    public static void SetClipboard(string? text, Image? image)
    {
        using var _ = Internal();
        if (image != null) Clipboard.SetImage(image);
        else if (text != null) Clipboard.SetDataObject(new DataObject(DataFormats.UnicodeText, text), true, 10, 50);
    }

    private static async Task<string?> CopyAsync()
    {
        uint seq = GetClipboardSequenceNumber();
        TextInjector.Chord(VK_CONTROL, 'C');
        for (int i = 0; i < 12; i++)
        {
            await Task.Delay(40);
            if (GetClipboardSequenceNumber() != seq) break;
        }
        if (GetClipboardSequenceNumber() == seq) return null; // копировать было нечего

        for (int i = 0; i < 5; i++)
        {
            try
            {
                if (!Clipboard.ContainsText()) return null;
                var t = Clipboard.GetText(TextDataFormat.UnicodeText);
                return string.IsNullOrEmpty(t) ? null : t;
            }
            catch (ExternalException)
            {
                await Task.Delay(30); // буфер занят другим процессом
            }
        }
        return null;
    }
}

/// <summary>Копия основных форматов буфера обмена (текст, HTML, RTF, файлы, изображение).</summary>
internal sealed class ClipboardSnapshot
{
    private string? _text, _html, _rtf;
    private string[]? _files;
    private Image? _image;

    public static ClipboardSnapshot Take()
    {
        var s = new ClipboardSnapshot();
        try
        {
            if (Clipboard.ContainsText(TextDataFormat.UnicodeText)) s._text = Clipboard.GetText(TextDataFormat.UnicodeText);
            if (Clipboard.ContainsText(TextDataFormat.Html)) s._html = Clipboard.GetText(TextDataFormat.Html);
            if (Clipboard.ContainsText(TextDataFormat.Rtf)) s._rtf = Clipboard.GetText(TextDataFormat.Rtf);
            if (Clipboard.ContainsFileDropList())
            {
                var list = Clipboard.GetFileDropList();
                s._files = new string[list.Count];
                list.CopyTo(s._files, 0);
            }
            if (Clipboard.ContainsImage()) s._image = Clipboard.GetImage() is { } img ? (Image)img.Clone() : null;
        }
        catch (Exception ex)
        {
            Log.Error("clipboard-snapshot", ex);
        }
        return s;
    }

    public void Restore()
    {
        try
        {
            if (_text == null && _html == null && _rtf == null && _files == null && _image == null)
            {
                Clipboard.Clear();
                return;
            }
            var data = new DataObject();
            if (_text != null) data.SetText(_text, TextDataFormat.UnicodeText);
            if (_html != null) data.SetText(_html, TextDataFormat.Html);
            if (_rtf != null) data.SetText(_rtf, TextDataFormat.Rtf);
            if (_files != null)
            {
                var sc = new System.Collections.Specialized.StringCollection();
                sc.AddRange(_files);
                data.SetFileDropList(sc);
            }
            if (_image != null) data.SetImage(_image);
            Clipboard.SetDataObject(data, true, 10, 50);
        }
        catch (Exception ex)
        {
            Log.Error("clipboard-restore", ex);
        }
    }
}
