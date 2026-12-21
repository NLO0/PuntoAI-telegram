using System.Diagnostics;
using System.Text.RegularExpressions;
using PuntoAI.Core.Settings;

namespace PuntoAI.Services;

internal enum SearchEngine { Yandex, Google }

/// <summary>Берёт выделенный текст и открывает поиск в браузере по умолчанию.</summary>
internal sealed class SearchService
{
    private readonly Func<AppSettings> _settings;
    private readonly Action<string, bool> _notify;
    private bool _busy;

    public SearchService(Func<AppSettings> settings, Action<string, bool> notify)
    {
        _settings = settings;
        _notify = notify;
    }

    public async Task RunAsync(SearchEngine engine)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            await Native.KeyState.WaitModifiersReleasedAsync();
            var cap = await ClipboardService.CaptureSelectionAsync(selectLineIfEmpty: false);
            var query = Regex.Replace((cap.Text ?? "").Trim(), @"\s+", " ");
            if (query.Length == 0)
            {
                _notify("Выделите текст, который нужно найти.", false);
                return;
            }
            if (query.Length > 400) query = query[..400];

            var s = _settings();
            var template = engine == SearchEngine.Yandex ? s.SearchUrlYandex : s.SearchUrlGoogle;
            var url = template.Replace("{0}", Uri.EscapeDataString(query));

            // Открываем только http(s) — шаблон лежит в json и не должен запускать произвольные программы.
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            {
                _notify("Неверный адрес поиска в settings.json.", true);
                return;
            }
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error("search", ex);
            _notify("Не удалось открыть поиск: " + ex.Message, true);
        }
        finally
        {
            _busy = false;
        }
    }
}
