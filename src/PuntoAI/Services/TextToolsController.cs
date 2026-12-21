using PuntoAI.Core.Layout;
using PuntoAI.Core.Text;
using PuntoAI.Native;
using PuntoAI.UI;
using static PuntoAI.Native.NativeMethods;

namespace PuntoAI.Services;

/// <summary>
/// Горячая клавиша → окно-меню операций над выделенным текстом (регистр, транслит, пробелы, раскладка).
/// Результат вставляется сразу, без окна подтверждения.
/// </summary>
internal sealed class TextToolsController
{
    private const int LayoutOp = -1;

    private static readonly (string Label, int Id)[] Items =
    {
        ("ПРОПИСНЫЕ", (int)TextOp.Upper),
        ("строчные", (int)TextOp.Lower),
        ("Как в предложениях", (int)TextOp.Sentence),
        ("Каждое Слово С Заглавной", (int)TextOp.Title),
        ("иНВЕРТИРОВАТЬ регистр", (int)TextOp.Invert),
        ("Транслит: кириллица → латиница", (int)TextOp.TranslitRuToLat),
        ("Транслит: латиница → кириллица", (int)TextOp.TranslitLatToRu),
        ("Убрать лишние пробелы", (int)TextOp.CollapseSpaces),
        ("Склеить строки в одну", (int)TextOp.JoinLines),
        ("Убрать пустые строки", (int)TextOp.RemoveEmptyLines),
        ("Конвертировать раскладку", LayoutOp),
    };

    private readonly Action<string, bool> _notify;
    private bool _busy;
    private long _busySince;

    public TextToolsController(Action<string, bool> notify) => _notify = notify;

    public async Task ShowAsync()
    {
        // Защита от «залипания»: если прошлый запуск почему-то не завершился, через 20 с разрешаем новый.
        if (_busy && Environment.TickCount64 - _busySince < 20_000) return;
        _busy = true;
        _busySince = Environment.TickCount64;

        try
        {
            var target = GetForegroundWindow();
            await KeyState.WaitModifiersReleasedAsync();

            // Выделение берём ДО показа окна: пока фокус в исходном приложении, Ctrl+C работает.
            var cap = await ClipboardService.CaptureSelectionAsync(selectLineIfEmpty: false);
            Log.Info($"text-tools: captured {cap.Text?.Length ?? 0} chars");
            if (string.IsNullOrEmpty(cap.Text))
            {
                _notify("Выделите текст, который нужно преобразовать.", false);
                return;
            }

            using var popup = new TextToolsPopup(Items, Cursor.Position);
            if (popup.ShowDialog() != DialogResult.OK) return;

            await ApplyAsync(popup.Chosen, cap.Text, target);
        }
        catch (Exception ex)
        {
            Log.Error("text-tools", ex);
            _notify("Ошибка: " + ex.Message, true);
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task ApplyAsync(int op, string text, IntPtr target)
    {
        string result;
        LayoutKind? switchTo = null;
        if (op == LayoutOp)
        {
            bool toRu = LayoutMap.DetectDirection(text) == ConversionDirection.ToRussian;
            result = LayoutMap.Convert(text, toRu);
            switchTo = toRu ? LayoutKind.Russian : LayoutKind.English;
        }
        else
        {
            result = TextTools.Apply((TextOp)op, text);
        }

        if (result == text)
        {
            _notify("Текст не изменился.", false);
            return;
        }

        ForegroundHelper.Force(target);
        await Task.Delay(150);
        await ClipboardService.PasteAsync(result);
        if (switchTo != null) LayoutHelper.Switch(switchTo.Value);
    }
}
