using System.Text.RegularExpressions;
using PuntoAI.Core.Clipboard;
using PuntoAI.Core.Input;
using PuntoAI.Native;
using PuntoAI.Services;

namespace PuntoAI.UI;

/// <summary>
/// Окно буфера обмена. Вкладка «История» — всё, что копировалось (текст и изображения);
/// вкладка «Шаблоны» — сохранённые тексты с горячими клавишами (Ctrl+1, Ctrl+Q …), работающими, пока окно активно.
/// </summary>
internal sealed class ClipboardForm : Form
{
    private static readonly string[] ReservedHotkeys = { "Ctrl+A", "Ctrl+C", "Ctrl+V", "Ctrl+X", "Ctrl+Z", "Ctrl+F" };

    private readonly ClipboardMonitor _monitor;
    private readonly Func<bool> _newestAtBottom;
    private readonly Label _selInfo = new() { AutoSize = true, Margin = new Padding(12, 8, 0, 0), ForeColor = SystemColors.GrayText };
    private bool _bulkSelect;
    private readonly List<ClipTemplate> _templates;
    private bool _forceClose;
    private bool _loadingTemplate;

    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill };
    private readonly TabPage _histTab = new("История");
    private readonly TabPage _tplTab = new("Шаблоны");

    // история
    private readonly TextBox _search = new() { Dock = DockStyle.Top, PlaceholderText = "Поиск (Ctrl+F), ↓ — перейти к списку" };
    private readonly ListView _list = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = true, GridLines = false };
    private readonly TextBox _previewText = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, BackColor = Color.White, WordWrap = true };
    private readonly PictureBox _previewImage = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, Visible = false, BackColor = Color.White };

    // шаблоны
    private readonly ListView _tplList = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false };
    private readonly TextBox _tplName = new() { Dock = DockStyle.Top };
    private readonly HotkeyBox _tplHotkey = new() { Dock = DockStyle.Top };
    private readonly TextBox _tplText = new() { Dock = DockStyle.Fill, Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Both, WordWrap = true };
    private readonly System.Windows.Forms.Timer _tplSaveTimer = new() { Interval = 1000 };

    public event Action<ClipItem>? PasteItemRequested;
    public event Action<string>? PasteTextRequested;
    public event Action<ClipTemplate>? PasteTemplateRequested;

    public ClipboardForm(ClipboardMonitor monitor, List<ClipTemplate> templates, Func<bool> newestAtBottom)
    {
        _monitor = monitor;
        _newestAtBottom = newestAtBottom;
        _templates = templates;

        Text = "PuntoAI — буфер обмена и шаблоны";
        Font = new Font("Segoe UI", 9.5f);
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(960, 620);
        MinimumSize = new Size(720, 460);
        TopMost = true;
        ShowInTaskbar = true;
        KeyPreview = true;

        BuildHistoryTab();
        BuildTemplatesTab();
        _tabs.TabPages.Add(_histTab);
        _tabs.TabPages.Add(_tplTab);
        Controls.Add(_tabs);

        _tplSaveTimer.Tick += (_, _) => { _tplSaveTimer.Stop(); ClipStore.SaveTemplates(_templates); };
        _monitor.Changed += () => { if (Visible && IsHandleCreated) BeginInvoke(new Action(RefreshHistory)); };
        _tabs.SelectedIndexChanged += (_, _) => { if (_tabs.SelectedTab == _tplTab) _tplList.Focus(); else _list.Focus(); };
    }

    public void ShowAndFocus()
    {
        _list.SelectedItems.Clear();
        RefreshHistory();
        RefreshTemplates(selectId: null);
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
        BringToFront();
        ForegroundHelper.Force(Handle);
        _tabs.SelectedTab = _histTab;
        _search.Clear();
        // Фокус сразу на содержимом: Ctrl+C забирает выбранное, Enter вставляет, ↑↓ — навигация.
        BeginInvoke(new Action(() =>
        {
            _list.Focus();
            if (_list.SelectedItems.Count > 0) _list.EnsureVisible(_list.SelectedItems[0].Index);
        }));
    }

    public void ForceClose()
    {
        _forceClose = true;
        _tplSaveTimer.Stop();
        ClipStore.SaveTemplates(_templates);
        Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_forceClose && e.CloseReason is CloseReason.UserClosing or CloseReason.None)
        {
            e.Cancel = true;
            Hide();
            _tplSaveTimer.Stop();
            ClipStore.SaveTemplates(_templates);
        }
        base.OnFormClosing(e);
    }

    // ================================================================= история

    private void BuildHistoryTab()
    {
        _list.Columns.Add("Содержимое", 360);
        _list.Columns.Add("Время", 105);
        _list.Columns.Add("Источник", 100);

        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical, SplitterDistance = 560 };
        split.Panel1.Controls.Add(_list);
        split.Panel1.Controls.Add(_search);
        split.Panel2.Controls.Add(_previewText);
        split.Panel2.Controls.Add(_previewImage);

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 44, Padding = new Padding(4, 6, 4, 0) };
        buttons.Controls.Add(MakeButton("Вставить (Enter)", () => PasteSelected()));
        buttons.Controls.Add(MakeButton("Копировать (Ctrl+C)", CopyAndHide));
        buttons.Controls.Add(MakeButton("В шаблоны", AddSelectedToTemplates));
        buttons.Controls.Add(MakeButton("Закрепить / открепить", TogglePinSelected));
        buttons.Controls.Add(MakeButton("Удалить (Del)", DeleteSelected));
        buttons.Controls.Add(MakeButton("Очистить…", ClearHistory));
        buttons.Controls.Add(_selInfo);

        _histTab.Controls.Add(split);
        _histTab.Controls.Add(buttons);

        _search.TextChanged += (_, _) => RefreshHistory();
        _list.SelectedIndexChanged += (_, _) => { if (!_bulkSelect) ShowPreview(); };
        _list.DoubleClick += (_, _) => PasteSelected();
        _list.KeyPress += (_, e) =>
        {
            // Печать прямо в списке уходит в поиск.
            if (char.IsControl(e.KeyChar)) return;
            e.Handled = true;
            _search.Focus();
            _search.Text += e.KeyChar;
            _search.SelectionStart = _search.TextLength;
        };
    }

    private static Button MakeButton(string text, Action onClick)
    {
        var b = new Button { Text = text, AutoSize = true, Height = 30, Margin = new Padding(2, 0, 2, 0), Padding = new Padding(6, 0, 6, 0) };
        b.Click += (_, _) => onClick();
        return b;
    }

    private void RefreshHistory()
    {
        var selected = _list.SelectedItems.Cast<ListViewItem>().Select(i => (string)i.Tag!).ToHashSet();
        string q = _search.Text.Trim();

        _list.BeginUpdate();
        _list.Items.Clear();
        IEnumerable<ClipItem> ordered = _newestAtBottom() ? _monitor.History.Items.AsEnumerable().Reverse() : _monitor.History.Items;
        foreach (var it in ordered)
        {
            if (q.Length > 0 && !Matches(it, q)) continue;
            var lvi = new ListViewItem(Describe(it)) { Tag = it.Id };
            lvi.SubItems.Add(FormatTime(it.CreatedUtc));
            lvi.SubItems.Add(it.Source);
            if (selected.Contains(it.Id)) lvi.Selected = true;
            _list.Items.Add(lvi);
        }
        _list.EndUpdate();

        if (_list.SelectedItems.Count == 0) SelectNewest();
        ShowPreview();
    }

    /// <summary>Выбирает самую новую запись (внизу или вверху — в зависимости от порядка) и прокручивает к ней.</summary>
    private void SelectNewest()
    {
        if (_list.Items.Count == 0) return;
        int idx = _newestAtBottom() ? _list.Items.Count - 1 : 0;
        _list.Items[idx].Selected = true;
        _list.Items[idx].Focused = true;
        _list.EnsureVisible(idx);
    }

    private static bool Matches(ClipItem it, string q) =>
        it.Kind == ClipKind.Text
            ? it.Text.Contains(q, StringComparison.CurrentCultureIgnoreCase)
            : "изображение image".Contains(q, StringComparison.CurrentCultureIgnoreCase) || it.Source.Contains(q, StringComparison.CurrentCultureIgnoreCase);

    private static string Describe(ClipItem it)
    {
        string pin = it.Pinned ? "📌 " : "";
        if (it.Kind == ClipKind.Image) return $"{pin}🖼 Изображение {it.Width}×{it.Height}";
        var oneLine = Regex.Replace(it.Text, @"\s+", " ").Trim();
        return pin + (oneLine.Length > 140 ? oneLine[..140] + "…" : oneLine);
    }

    private static string FormatTime(DateTime utc)
    {
        var local = utc.ToLocalTime();
        return local.Date == DateTime.Today ? local.ToString("HH:mm:ss") : local.ToString("dd.MM HH:mm");
    }

    /// <summary>Выбранные записи в том порядке, в котором они показаны в списке (сверху вниз).</summary>
    private List<ClipItem> SelectedItems()
    {
        var byId = _monitor.History.Items.ToDictionary(i => i.Id);
        return _list.SelectedItems.Cast<ListViewItem>()
            .OrderBy(l => l.Index)
            .Select(l => byId.TryGetValue((string)l.Tag!, out var it) ? it : null)
            .Where(i => i != null)
            .Select(i => i!)
            .ToList();
    }

    /// <summary>
    /// Склеивает текстовые записи выделения: каждая с новой строки, в порядке списка (сверху вниз).
    /// Изображения пропускаются.
    /// </summary>
    private string? ComposeText(List<ClipItem> items, out int skippedImages)
    {
        skippedImages = items.Count(i => i.Kind != ClipKind.Text);
        var texts = items.Where(i => i.Kind == ClipKind.Text).Select(i => i.Text).ToList();
        if (texts.Count == 0) return null;
        return string.Join("\r\n", texts.Select(t => t.TrimEnd('\r', '\n')));
    }

    private void ShowPreview()
    {
        var old = _previewImage.Image;
        _previewImage.Image = null;
        old?.Dispose();

        var items = SelectedItems();
        _selInfo.Text = "";
        if (items.Count == 0)
        {
            _previewText.Text = "";
            _previewText.Visible = true;
            _previewImage.Visible = false;
            return;
        }

        if (items.Count > 1)
        {
            // Предпросмотр того, что будет вставлено/скопировано.
            var composed = ComposeText(items, out int skipped) ?? "";
            _selInfo.Text = $"Выбрано: {items.Count}" + (skipped > 0 ? $" (изображения пропускаются: {skipped})" : "");
            var preview = composed.Length > 20000 ? composed[..20000] + "…" : composed;
            _previewText.Text = preview.Replace("\r\n", "\n").Replace("\n", "\r\n");
            _previewText.Visible = true;
            _previewImage.Visible = false;
            return;
        }

        var it = items[0];
        if (it.Kind == ClipKind.Image)
        {
            _previewImage.Image = it.ImageFile != null ? ClipStore.LoadImage(it.ImageFile) : null;
            _previewImage.Visible = true;
            _previewText.Visible = false;
        }
        else
        {
            var t = it.Text.Length > 20000 ? it.Text[..20000] + "…" : it.Text;
            _previewText.Text = t.Replace("\r\n", "\n").Replace("\n", "\r\n");
            _previewText.Visible = true;
            _previewImage.Visible = false;
        }
    }

    private void PasteSelected()
    {
        var items = SelectedItems();
        if (items.Count == 0 && _list.Items.Count > 0)
        {
            int idx = _newestAtBottom() ? _list.Items.Count - 1 : 0;
            var first = _monitor.History.Items.FirstOrDefault(i => i.Id == (string)_list.Items[idx].Tag!);
            if (first != null) items.Add(first);
        }
        if (items.Count == 0) return;

        if (items.Count == 1) { PasteItemRequested?.Invoke(items[0]); return; }

        var composed = ComposeText(items, out _);
        if (composed != null) PasteTextRequested?.Invoke(composed);
    }

    /// <summary>Ctrl+C: кладёт выбранное (запись истории или шаблон) в буфер обмена и закрывает окно — без вставки.</summary>
    private void CopyAndHide()
    {
        if (_tabs.SelectedTab == _tplTab)
        {
            var t = SelectedTemplate();
            if (t == null) return;
            ClipboardService.SetClipboard(TemplateExpander.Expand(t.Text, DateTime.Now), null);
        }
        else
        {
            var selected = SelectedItems();
            if (selected.Count > 1)
            {
                var composed = ComposeText(selected, out _);
                if (composed == null) return;
                ClipboardService.SetClipboard(composed, null);
                Close();
                return;
            }
            var it = selected.FirstOrDefault();
            if (it == null) return;
            if (it.Kind == ClipKind.Text) ClipboardService.SetClipboard(it.Text, null);
            else if (it.ImageFile != null)
            {
                using var img = ClipStore.LoadImage(it.ImageFile);
                if (img == null) return;
                ClipboardService.SetClipboard(null, img);
            }
            _monitor.Promote(it);
        }
        Close(); // Close() здесь только прячет окно
    }

    private void AddSelectedToTemplates()
    {
        var it = SelectedItems().FirstOrDefault(i => i.Kind == ClipKind.Text);
        if (it == null)
        {
            MessageBox.Show(this, "В шаблоны можно добавить только текст.", "PuntoAI", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var firstLine = Regex.Replace(it.Text, @"\s+", " ").Trim();
        var t = new ClipTemplate { Name = firstLine.Length > 40 ? firstLine[..40] + "…" : firstLine, Text = it.Text };
        _templates.Add(t);
        ClipStore.SaveTemplates(_templates);
        _tabs.SelectedTab = _tplTab;
        RefreshTemplates(t.Id);
    }

    private void TogglePinSelected()
    {
        foreach (var it in SelectedItems()) _monitor.TogglePin(it);
    }

    private void DeleteSelected()
    {
        var items = SelectedItems();
        if (items.Count > 0) _monitor.Remove(items);
    }

    private void ClearHistory()
    {
        var answer = MessageBox.Show(this, "Очистить всю историю буфера обмена? Закреплённые элементы останутся.", "PuntoAI",
            MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer == DialogResult.Yes) _monitor.Clear(keepPinned: true);
    }

    // ================================================================= шаблоны

    private void BuildTemplatesTab()
    {
        _tplList.Columns.Add("Клавиша", 90);
        _tplList.Columns.Add("Название", 230);

        var left = new Panel { Dock = DockStyle.Left, Width = 360 };
        var leftButtons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 76, Padding = new Padding(2, 6, 2, 0) };
        leftButtons.Controls.Add(MakeButton("Добавить", AddTemplate));
        leftButtons.Controls.Add(MakeButton("Удалить", DeleteTemplate));
        leftButtons.Controls.Add(MakeButton("↑", () => MoveTemplate(-1)));
        leftButtons.Controls.Add(MakeButton("↓", () => MoveTemplate(1)));
        leftButtons.Controls.Add(MakeButton("Вставить (Enter)", PasteSelectedTemplate));
        leftButtons.Controls.Add(MakeButton("Копировать (Ctrl+C)", CopyAndHide));
        left.Controls.Add(_tplList);
        left.Controls.Add(leftButtons);

        var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10, 0, 0, 0) };
        right.Controls.Add(_tplText);
        right.Controls.Add(new Label { Text = "Текст (можно использовать {date}, {time}, {datetime})", Dock = DockStyle.Top, Height = 22, TextAlign = ContentAlignment.BottomLeft });
        right.Controls.Add(_tplHotkey);
        right.Controls.Add(new Label { Text = "Горячая клавиша в этом окне (нажмите сочетание, Esc — очистить)", Dock = DockStyle.Top, Height = 22, TextAlign = ContentAlignment.BottomLeft });
        right.Controls.Add(_tplName);
        right.Controls.Add(new Label { Text = "Название", Dock = DockStyle.Top, Height = 22, TextAlign = ContentAlignment.BottomLeft });

        _tplTab.Controls.Add(right);
        _tplTab.Controls.Add(left);

        _tplList.SelectedIndexChanged += (_, _) => LoadTemplateIntoEditor();
        _tplList.DoubleClick += (_, _) => PasteSelectedTemplate();
        _tplName.TextChanged += (_, _) => OnTemplateEdited();
        _tplText.TextChanged += (_, _) => OnTemplateEdited();
        _tplHotkey.TextChanged += (_, _) => OnTemplateHotkeyChanged();
    }

    private ClipTemplate? SelectedTemplate()
    {
        if (_tplList.SelectedItems.Count == 0) return null;
        var id = (string)_tplList.SelectedItems[0].Tag!;
        return _templates.FirstOrDefault(t => t.Id == id);
    }

    private void RefreshTemplates(string? selectId)
    {
        selectId ??= SelectedTemplate()?.Id;
        _tplList.BeginUpdate();
        _tplList.Items.Clear();
        foreach (var t in _templates)
        {
            var lvi = new ListViewItem(t.Hotkey) { Tag = t.Id };
            lvi.SubItems.Add(t.Name);
            lvi.Selected = t.Id == selectId;
            _tplList.Items.Add(lvi);
        }
        _tplList.EndUpdate();
        if (_tplList.SelectedItems.Count == 0 && _tplList.Items.Count > 0) _tplList.Items[0].Selected = true;
        LoadTemplateIntoEditor();
    }

    private void LoadTemplateIntoEditor()
    {
        _loadingTemplate = true;
        var t = SelectedTemplate();
        _tplName.Text = t?.Name ?? "";
        _tplHotkey.Text = t?.Hotkey ?? "";
        _tplText.Text = (t?.Text ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n");
        bool enabled = t != null;
        _tplName.Enabled = _tplHotkey.Enabled = _tplText.Enabled = enabled;
        _loadingTemplate = false;
    }

    private void OnTemplateEdited()
    {
        if (_loadingTemplate) return;
        var t = SelectedTemplate();
        if (t == null) return;
        t.Name = _tplName.Text;
        t.Text = _tplText.Text.Replace("\r\n", "\n");
        if (_tplList.SelectedItems.Count > 0) _tplList.SelectedItems[0].SubItems[1].Text = t.Name;
        _tplSaveTimer.Stop();
        _tplSaveTimer.Start();
    }

    private void OnTemplateHotkeyChanged()
    {
        if (_loadingTemplate) return;
        var t = SelectedTemplate();
        if (t == null) return;

        string value = _tplHotkey.Text.Trim();
        if (value.Length > 0)
        {
            string? problem = null;
            if (!HotkeyGesture.TryParse(value, out var g) || (!g.Ctrl && !g.Alt)) problem = "Используйте сочетание с Ctrl или Alt, например Ctrl+1 или Ctrl+Q.";
            else if (ReservedHotkeys.Contains(g.ToString(), StringComparer.OrdinalIgnoreCase)) problem = $"{g} зарезервировано для работы с текстом (копирование, вставка, поиск и т.д.).";
            else if (_templates.Any(o => o.Id != t.Id && HotkeyGesture.TryParse(o.Hotkey, out var og) && og.Equals(g))) problem = $"{g} уже назначено другому шаблону.";

            if (problem != null)
            {
                MessageBox.Show(this, problem, "PuntoAI", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _loadingTemplate = true;
                _tplHotkey.Text = t.Hotkey;
                _loadingTemplate = false;
                return;
            }
            value = g.ToString();
        }

        t.Hotkey = value;
        if (_tplList.SelectedItems.Count > 0) _tplList.SelectedItems[0].Text = value;
        _tplSaveTimer.Stop();
        _tplSaveTimer.Start();
    }

    private void AddTemplate()
    {
        var t = new ClipTemplate { Name = "Новый шаблон" };
        _templates.Add(t);
        ClipStore.SaveTemplates(_templates);
        RefreshTemplates(t.Id);
        _tplName.Focus();
        _tplName.SelectAll();
    }

    private void DeleteTemplate()
    {
        var t = SelectedTemplate();
        if (t == null) return;
        if (MessageBox.Show(this, $"Удалить шаблон «{t.Name}»?", "PuntoAI", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        _templates.Remove(t);
        ClipStore.SaveTemplates(_templates);
        RefreshTemplates(null);
    }

    private void MoveTemplate(int delta)
    {
        var t = SelectedTemplate();
        if (t == null) return;
        int i = _templates.IndexOf(t), j = i + delta;
        if (j < 0 || j >= _templates.Count) return;
        (_templates[i], _templates[j]) = (_templates[j], _templates[i]);
        ClipStore.SaveTemplates(_templates);
        RefreshTemplates(t.Id);
    }

    private void PasteSelectedTemplate()
    {
        var t = SelectedTemplate();
        if (t != null) PasteTemplateRequested?.Invoke(t);
    }

    // ================================================================= клавиши

    private bool IsEditingText() =>
        ActiveControl is HotkeyBox || (ActiveControl is TextBoxBase tb && !tb.ReadOnly);

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { Close(); return true; }                         // Close() у нас только прячет окно
        if (keyData == (Keys.Control | Keys.F)) { _tabs.SelectedTab = _histTab; _search.Focus(); _search.SelectAll(); return true; }

        // Ctrl+A в списке истории — выделить все записи.
        if (keyData == (Keys.Control | Keys.A) && ActiveControl == _list)
        {
            _bulkSelect = true;
            _list.BeginUpdate();
            foreach (ListViewItem i in _list.Items) i.Selected = true;
            _list.EndUpdate();
            _bulkSelect = false;
            ShowPreview();
            return true;
        }

        // Ctrl+C: если в поле ввода выделен фрагмент — обычное копирование, иначе забираем выбранную запись и закрываем окно.
        if (keyData == (Keys.Control | Keys.C))
        {
            bool editingEditor = IsEditingText() && ActiveControl != _search;
            bool hasSelection = ActiveControl is TextBoxBase tb && tb.SelectionLength > 0;
            if (!editingEditor && !hasSelection) { CopyAndHide(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // Горячие клавиши шаблонов работают, пока окно активно и вы не набираете текст в полях ввода.
        if (!IsEditingText())
        {
            int vk = (int)(keyData & Keys.KeyCode);
            bool ctrl = (keyData & Keys.Control) != 0, alt = (keyData & Keys.Alt) != 0, shift = (keyData & Keys.Shift) != 0;
            foreach (var t in _templates)
            {
                if (HotkeyGesture.TryParse(t.Hotkey, out var g) && g.Matches(vk, ctrl, alt, shift, false))
                {
                    PasteTemplateRequested?.Invoke(t);
                    return true;
                }
            }
        }

        if (_tabs.SelectedTab == _histTab)
        {
            if (keyData == Keys.Down && ActiveControl == _search && _list.Items.Count > 0) { _list.Focus(); return true; }
            if (keyData == Keys.Enter && (ActiveControl == _list || ActiveControl == _search)) { PasteSelected(); return true; }
            if (keyData == Keys.Delete && ActiveControl == _list) { DeleteSelected(); return true; }
        }
        else if (keyData == Keys.Enter && ActiveControl == _tplList)
        {
            PasteSelectedTemplate();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
