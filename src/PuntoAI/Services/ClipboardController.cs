using PuntoAI.Core.Clipboard;
using PuntoAI.Core.Settings;
using PuntoAI.Native;
using PuntoAI.UI;
using static PuntoAI.Native.NativeMethods;

namespace PuntoAI.Services;

/// <summary>Показывает окно буфера обмена и вставляет выбранное в приложение, из которого оно было вызвано.</summary>
internal sealed class ClipboardController : IDisposable
{
    private readonly ClipboardMonitor _monitor;
    private readonly Action<string, bool> _notify;
    private readonly List<ClipTemplate> _templates = ClipStore.LoadTemplates();
    private ClipboardForm? _form;
    private IntPtr _target;

    private readonly Func<AppSettings> _settings;

    public ClipboardController(ClipboardMonitor monitor, Func<AppSettings> settings, Action<string, bool> notify)
    {
        _monitor = monitor;
        _settings = settings;
        _notify = notify;
    }

    public void Show()
    {
        if (!ForegroundInfo.IsOwnWindow()) _target = GetForegroundWindow();

        if (_form == null || _form.IsDisposed)
        {
            _form = new ClipboardForm(_monitor, _templates, () => _settings().ClipboardNewestAtBottom);
            _form.PasteItemRequested += item => _ = PasteItemAsync(item);
            _form.PasteTextRequested += text => _ = PasteTextAsync(text);
            _form.PasteTemplateRequested += tpl => _ = PasteTemplateAsync(tpl);
        }
        _form.ShowAndFocus();
    }

    private async Task PasteItemAsync(ClipItem item)
    {
        try
        {
            Image? image = null;
            if (item.Kind == ClipKind.Image)
            {
                image = item.ImageFile != null ? ClipStore.LoadImage(item.ImageFile) : null;
                if (image == null) { _notify("Файл изображения не найден.", true); return; }
            }

            _form?.Hide();
            ForegroundHelper.Force(_target);
            await Task.Delay(150);
            await ClipboardService.PasteKeepAsync(item.Kind == ClipKind.Text ? item.Text : null, image);
            image?.Dispose();
            _monitor.Promote(item);
        }
        catch (Exception ex)
        {
            Log.Error("clip-paste", ex);
            _notify("Не удалось вставить: " + ex.Message, true);
        }
    }

    /// <summary>Вставка нескольких записей истории, склеенных построчно.</summary>
    private async Task PasteTextAsync(string text)
    {
        try
        {
            _form?.Hide();
            ForegroundHelper.Force(_target);
            await Task.Delay(150);
            await ClipboardService.PasteKeepAsync(text, null);
        }
        catch (Exception ex)
        {
            Log.Error("clip-paste-multi", ex);
            _notify("Не удалось вставить: " + ex.Message, true);
        }
    }

    private async Task PasteTemplateAsync(ClipTemplate template)
    {
        try
        {
            var text = TemplateExpander.Expand(template.Text, DateTime.Now);
            _form?.Hide();
            ForegroundHelper.Force(_target);
            await Task.Delay(150);
            await ClipboardService.PasteKeepAsync(text, null);
        }
        catch (Exception ex)
        {
            Log.Error("template-paste", ex);
            _notify("Не удалось вставить шаблон: " + ex.Message, true);
        }
    }

    public void Dispose()
    {
        if (_form != null && !_form.IsDisposed) _form.ForceClose();
    }
}
