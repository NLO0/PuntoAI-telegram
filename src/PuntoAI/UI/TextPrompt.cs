namespace PuntoAI.UI;

/// <summary>Маленький диалог «введите текст» (название подключения и т.п.).</summary>
internal static class TextPrompt
{
    public static string? Ask(IWin32Window owner, string title, string label, string initial)
    {
        using var form = new Form
        {
            Text = title, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, ClientSize = new Size(400, 120),
            Font = new Font("Segoe UI", 9.5f),
        };
        var lbl = new Label { Text = label, Left = 12, Top = 12, Width = 376 };
        var box = new TextBox { Text = initial, Left = 12, Top = 38, Width = 376 };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Left = 218, Top = 78, Width = 80 };
        var cancel = new Button { Text = "Отмена", DialogResult = DialogResult.Cancel, Left = 308, Top = 78, Width = 80 };
        form.Controls.AddRange(new Control[] { lbl, box, ok, cancel });
        form.AcceptButton = ok;
        form.CancelButton = cancel;
        form.Shown += (_, _) => { box.Focus(); box.SelectAll(); };

        return form.ShowDialog(owner) == DialogResult.OK && !string.IsNullOrWhiteSpace(box.Text) ? box.Text.Trim() : null;
    }
}
