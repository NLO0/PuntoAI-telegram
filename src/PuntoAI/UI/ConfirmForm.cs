using PuntoAI.Core.Diff;

namespace PuntoAI.UI;

/// <summary>
/// Окно подтверждения: слева исходный текст, справа результат. Каждую правку можно отклонить галочкой —
/// итоговый текст пересобирается из принятых правок.
/// </summary>
internal sealed class ConfirmForm : Form
{
    private static readonly Color DelColor = Color.FromArgb(255, 200, 200);
    private static readonly Color InsColor = Color.FromArgb(190, 235, 190);

    private readonly List<DiffPart> _parts;
    private readonly List<int> _changeIndexes = new();
    private readonly bool[] _accepted;
    private readonly RichTextBox _left = NewBox();
    private readonly RichTextBox _right = NewBox();
    private readonly CheckedListBox _list = new() { Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false };

    public string? ResultText { get; private set; }

    public ConfirmForm(string original, List<DiffPart> parts, string info, double changeRatio, bool[]? initialAccepted = null)
    {
        _parts = parts;
        for (int i = 0; i < parts.Count; i++)
            if (parts[i].Kind == DiffKind.Change) _changeIndexes.Add(i);
        _accepted = initialAccepted is { } ia && ia.Length == _changeIndexes.Count
            ? (bool[])ia.Clone()
            : Enumerable.Repeat(true, _changeIndexes.Count).ToArray();
        int flagged = _accepted.Count(a => !a);

        Text = "PuntoAI — проверка текста";
        Font = new Font("Segoe UI", 10f);
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(980, 640);
        MinimumSize = new Size(700, 480);
        TopMost = true;
        ShowInTaskbar = false;
        KeyPreview = true;

        bool warn = changeRatio >= 0.4;
        var header = new Label
        {
            Dock = DockStyle.Top,
            Height = warn ? 52 : 30,
            Padding = new Padding(8, 6, 8, 0),
            Text = info + $"  •  правок: {_changeIndexes.Count}" +
                   (flagged > 0 ? $"\n⚠ Не отмечено правок, требующих проверки: {flagged}. Отметьте те, с которыми согласны." : "") +
                   (warn ? "\n⚠ Модель изменила много текста — проверьте правки внимательно." : ""),
            ForeColor = warn ? Color.DarkOrange : SystemColors.GrayText,
        };

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Padding = new Padding(8, 0, 8, 0) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        grid.Controls.Add(new Label { Text = "Исходный текст", Dock = DockStyle.Fill, TextAlign = ContentAlignment.BottomLeft }, 0, 0);
        grid.Controls.Add(new Label { Text = "После исправления (предпросмотр)", Dock = DockStyle.Fill, TextAlign = ContentAlignment.BottomLeft }, 1, 0);
        _left.Margin = new Padding(0, 0, 4, 0);
        _right.Margin = new Padding(4, 0, 0, 0);
        grid.Controls.Add(_left, 0, 1);
        grid.Controls.Add(_right, 1, 1);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 200, Padding = new Padding(8) };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 170, FlowDirection = FlowDirection.TopDown };
        var apply = new Button { Text = "Применить", DialogResult = DialogResult.None, Width = 160, Height = 34 };
        var cancel = new Button { Text = "Отмена (Esc)", DialogResult = DialogResult.Cancel, Width = 160, Height = 34 };
        var all = new Button { Text = "Принять все", Width = 160, Height = 30 };
        var none = new Button { Text = "Отклонить все", Width = 160, Height = 30 };
        buttons.Controls.AddRange(new Control[] { apply, cancel, all, none });
        bottom.Controls.Add(_list);
        bottom.Controls.Add(buttons);

        for (int k = 0; k < _changeIndexes.Count; k++)
            _list.Items.Add((_accepted[k] ? "" : "⚠ ") + Describe(_parts[_changeIndexes[k]]), _accepted[k]);

        Controls.Add(grid);
        Controls.Add(bottom);
        Controls.Add(header);

        AcceptButton = apply;
        CancelButton = cancel;

        apply.Click += (_, _) =>
        {
            ResultText = DiffEngine.Apply(_parts, _accepted);
            DialogResult = DialogResult.OK;
        };
        all.Click += (_, _) => SetAll(true);
        none.Click += (_, _) => SetAll(false);
        _list.ItemCheck += (_, e) =>
        {
            _accepted[e.Index] = e.NewValue == CheckState.Checked;
            BeginInvoke(new Action(Render)); // после того как CheckedListBox обновит своё состояние
        };

        Shown += (_, _) => { Activate(); apply.Focus(); };
        Render();
    }

    private void SetAll(bool value)
    {
        for (int i = 0; i < _list.Items.Count; i++) _list.SetItemChecked(i, value);
    }

    private void Render()
    {
        _left.Clear();
        _right.Clear();
        int k = 0;
        foreach (var part in _parts)
        {
            if (part.Kind == DiffKind.Equal)
            {
                Append(_left, part.Old, null);
                Append(_right, part.Old, null);
                continue;
            }
            Append(_left, part.Old, DelColor);
            if (_accepted[k]) Append(_right, part.New, InsColor);
            else Append(_right, part.Old, null);
            k++;
        }
        _left.SelectionStart = 0;
        _right.SelectionStart = 0;
        _left.ScrollToCaret();
        _right.ScrollToCaret();
    }

    private static void Append(RichTextBox box, string text, Color? back)
    {
        if (text.Length == 0) return;
        box.SelectionStart = box.TextLength;
        box.SelectionLength = 0;
        box.SelectionBackColor = back ?? Color.White;
        box.SelectedText = text;
    }

    private static RichTextBox NewBox() => new()
    {
        Dock = DockStyle.Fill,
        ReadOnly = true,
        BackColor = Color.White,
        BorderStyle = BorderStyle.FixedSingle,
        DetectUrls = false,
        Font = new Font("Segoe UI", 11f),
    };

    private static string Describe(DiffPart p) => $"{Show(p.Old)}   →   {Show(p.New)}";

    private static string Show(string s)
    {
        if (s.Length == 0) return "∅";
        if (string.IsNullOrWhiteSpace(s)) return "␣";
        s = s.Replace("\r", "").Replace("\n", "⏎");
        return s.Length > 45 ? s[..45] + "…" : s;
    }
}
