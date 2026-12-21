namespace PuntoAI.UI;

/// <summary>Небольшое окно-меню у курсора: стрелки + Enter, клик мышью или цифры 1…9, 0, «−». Esc или потеря фокуса — отмена.</summary>
internal sealed class TextToolsPopup : Form
{
    private readonly ListBox _list = new()
    {
        Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, IntegralHeight = false, Font = new Font("Segoe UI", 10.5f),
    };
    private readonly int[] _ids;
    private bool _shown;

    public int Chosen { get; private set; }

    public TextToolsPopup(IReadOnlyList<(string Label, int Id)> items, Point screenPosition)
    {
        _ids = items.Select(i => i.Id).ToArray();

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = SystemColors.ControlDark;
        Padding = new Padding(1);

        for (int i = 0; i < items.Count; i++) _list.Items.Add($" {KeyLabel(i)}   {items[i].Label}");
        _list.SelectedIndex = 0;
        Controls.Add(_list);

        ClientSize = new Size(360, items.Count * (_list.ItemHeight + 1) + 10);
        var area = Screen.FromPoint(screenPosition).WorkingArea;
        Location = new Point(
            Math.Max(area.Left, Math.Min(screenPosition.X, area.Right - Width)),
            Math.Max(area.Top, Math.Min(screenPosition.Y, area.Bottom - Height)));

        _list.MouseMove += (_, e) =>
        {
            int i = _list.IndexFromPoint(e.Location);
            if (i >= 0 && i != _list.SelectedIndex) _list.SelectedIndex = i;
        };
        _list.MouseUp += (_, e) =>
        {
            int i = _list.IndexFromPoint(e.Location);
            if (i >= 0) Accept(i);
        };

        Shown += (_, _) =>
        {
            Native.ForegroundHelper.Force(Handle);
            Activate();
            _list.Focus();
            _shown = true;
        };
        Deactivate += (_, _) => { if (_shown && DialogResult == DialogResult.None) DialogResult = DialogResult.Cancel; };
    }

    private static string KeyLabel(int index) => index switch { < 9 => (index + 1).ToString(), 9 => "0", _ => "–" };

    private static int KeyIndex(Keys key) => key switch
    {
        >= Keys.D1 and <= Keys.D9 => key - Keys.D1,
        >= Keys.NumPad1 and <= Keys.NumPad9 => key - Keys.NumPad1,
        Keys.D0 or Keys.NumPad0 => 9,
        Keys.OemMinus or Keys.Subtract => 10,
        _ => -1,
    };

    private void Accept(int index)
    {
        if (index < 0 || index >= _ids.Length) return;
        Chosen = _ids[index];
        DialogResult = DialogResult.OK;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { DialogResult = DialogResult.Cancel; return true; }
        if (keyData == Keys.Enter) { Accept(_list.SelectedIndex); return true; }
        int idx = KeyIndex(keyData);
        if (idx >= 0) { Accept(idx); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
