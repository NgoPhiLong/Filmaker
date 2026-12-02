using System.Globalization;
using LongAnimation.Core.PowerPoint;

namespace LongAnimation.PowerPoint;

internal sealed class PowerPointEditor : Form
{
    private readonly object _application;
    private PowerPointSelection? _slide;
    private SelectedShape? _shape;
    private bool _loading;
    private bool _slideDirty;
    private bool _shapeDirty;
    private bool _shutdown;
    private bool _closeAfterCancel;
    private CancellationTokenSource? _export;

    private readonly Label _slideLabel = new() { AutoSize = true, Text = "Chưa nạp slide." };
    private readonly Label _shapeLabel = new() { AutoSize = true, Text = "Chưa nạp hình." };
    private readonly Label _status = new() { AutoSize = true, Text = "Chọn slide trong PowerPoint rồi bấm Nạp slide." };
    private readonly NumericUpDown _duration = new()
        { Name = "DurationSeconds", Minimum = 1, Maximum = 600, DecimalPlaces = 1, Increment = 0.5m, Width = 75 };
    private readonly CheckBox _captions = new() { Name = "Captions", Text = "Hiện phụ đề thoại tự động", AutoSize = true };
    private readonly DataGridView _lines = new()
    {
        Name = "DialogueLines", Dock = DockStyle.Fill, AllowUserToAddRows = true, AllowUserToDeleteRows = true,
        RowHeadersWidth = 28, AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.DisplayedCells, MultiSelect = false,
    };
    private readonly ComboBox _role = ChoiceBox("LayerRole");
    private readonly NumericUpDown _startLine = AnchorNumber("StartLine");
    private readonly NumericUpDown _endLine = AnchorNumber("EndLine");
    private readonly TextBox _startMs = new() { Name = "StartMilliseconds", Width = 90 };
    private readonly TextBox _endMs = new() { Name = "EndMilliseconds", Width = 90 };
    private readonly ComboBox _resolution = ChoiceBox("Resolution");
    private readonly ComboBox _fps = ChoiceBox("Fps");
    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill };
    private readonly Button _loadSlide = Button("Nạp slide đang chọn", "LoadSlide");
    private readonly Button _exportButton = Button("Xuất MP4…", "Export");
    private readonly Button _cancelExport = Button("Hủy xuất", "CancelExport");
    private readonly ProgressBar _progress = new() { Dock = DockStyle.Fill, Minimum = 0, Maximum = 100, Height = 20 };

    public PowerPointEditor(object application)
    {
        _application = application;
        Name = "PowerPointEditor";
        Text = "Long Animation — PowerPoint";
        StartPosition = FormStartPosition.CenterScreen;
        Width = 1000;
        Height = 780;
        MinimumSize = new Size(850, 620);
        AutoScaleMode = AutoScaleMode.Dpi;

        _role.Items.AddRange(
        [
            new Choice<PowerPointLayerRole>("Nhân vật", PowerPointLayerRole.Character),
            new Choice<PowerPointLayerRole>("Chữ", PowerPointLayerRole.Text),
            new Choice<PowerPointLayerRole>("Đạo cụ", PowerPointLayerRole.Prop),
            new Choice<PowerPointLayerRole>("Khác", PowerPointLayerRole.Other),
        ]);
        _role.SelectedIndex = 0;
        _resolution.Items.AddRange(
        [
            new Choice<int>("1080 × 1920", 1080),
            new Choice<int>("540 × 960", 540),
            new Choice<int>("≈270 × 480 (thử nhanh)", 270),
        ]);
        _resolution.SelectedIndex = 0;
        _fps.Items.AddRange([12, 15, 24, 25, 30, 50, 60]);
        _fps.SelectedItem = 15;
        _cancelExport.Enabled = false;
        ConfigureGrid();
        _tabs.TabPages.Add(SlideTab());
        _tabs.TabPages.Add(ShapeTab());

        var help = Button("Hướng dẫn", "Help");
        help.Click += (_, _) => ShowGuide();
        _loadSlide.Click += (_, _) => Run(LoadSlide);
        _exportButton.Click += async (_, _) => await ExportAsync();
        _cancelExport.Click += (_, _) =>
        {
            _export?.Cancel();
            _status.Text = "Đã yêu cầu hủy; nếu PowerPoint đang dựng, hãy chờ file tạm hoàn tất.";
        };
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1, RowCount = 6 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(Flow(_loadSlide, help), 0, 0);
        root.Controls.Add(_slideLabel, 0, 1);
        root.Controls.Add(_tabs, 0, 2);
        root.Controls.Add(Flow(new Label { Text = "Video dọc:", AutoSize = true }, _resolution,
            new Label { Text = "FPS:", AutoSize = true }, _fps, _exportButton, _cancelExport), 0, 3);
        root.Controls.Add(_progress, 0, 4);
        root.Controls.Add(_status, 0, 5);
        Controls.Add(root);

        _duration.ValueChanged += (_, _) => MarkSlideDirty();
        _captions.CheckedChanged += (_, _) => MarkSlideDirty();
        _lines.CellBeginEdit += (_, _) => MarkSlideDirty();
        _lines.CellValueChanged += (_, _) => MarkSlideDirty();
        _lines.UserAddedRow += (_, _) => MarkSlideDirty();
        _lines.UserDeletedRow += (_, _) => MarkSlideDirty();
        _role.SelectedIndexChanged += (_, _) => MarkShapeDirty();
        _startLine.ValueChanged += (_, _) => MarkShapeDirty();
        _endLine.ValueChanged += (_, _) => MarkShapeDirty();
        _startMs.TextChanged += (_, _) => MarkShapeDirty();
        _endMs.TextChanged += (_, _) => MarkShapeDirty();
        FormClosing += OnEditorClosing;
    }

    public void Shutdown()
    {
        _shutdown = true;
        _export?.Cancel();
        Close();
    }

    private TabPage SlideTab()
    {
        var save = Button("Lưu cấu hình slide", "SaveSlide");
        save.Click += (_, _) => Run(SaveSlide);
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(8), ColumnCount = 1, RowCount = 3 };
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        panel.Controls.Add(Flow(new Label { Text = "Thời lượng tối thiểu (giây):", AutoSize = true }, _duration, _captions, save), 0, 0);
        panel.Controls.Add(Hint("Mỗi hàng là một câu. Chọn file giọng nếu có; thiếu giọng sẽ ước tính thời gian và không có tiếng. Xóa hàng bằng phím Delete."), 0, 1);
        panel.Controls.Add(_lines, 0, 2);
        var tab = new TabPage("Slide và lời thoại");
        tab.Controls.Add(panel);
        return tab;
    }

    private TabPage ShapeTab()
    {
        var load = Button("Nạp hình đang chọn", "LoadShape");
        var save = Button("Lưu mốc cho hình", "SaveShape");
        var clear = Button("Bỏ mốc của hình", "ClearShape");
        load.Click += (_, _) => Run(LoadShape);
        save.Click += (_, _) => Run(SaveShape);
        clear.Click += (_, _) => Run(ClearShape);
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(8), ColumnCount = 1, RowCount = 7 };
        for (var i = 0; i < 6; i++) panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        panel.Controls.Add(Flow(load, save, clear), 0, 0);
        panel.Controls.Add(_shapeLabel, 0, 1);
        panel.Controls.Add(Flow(new Label { Text = "Vai trò:", AutoSize = true }, _role), 0, 2);
        panel.Controls.Add(Flow(new Label { Text = "Bắt đầu từ câu:", AutoSize = true }, _startLine,
            new Label { Text = "hoặc từ ms:", AutoSize = true }, _startMs), 0, 3);
        panel.Controls.Add(Flow(new Label { Text = "Kết thúc trước câu:", AutoSize = true }, _endLine,
            new Label { Text = "hoặc trước ms:", AutoSize = true }, _endMs), 0, 4);
        panel.Controls.Add(Hint("Số câu 0 hoặc ô ms trống nghĩa là đầu/cuối slide. Mỗi mốc chỉ chọn câu hoặc ms. Hình có mốc sẽ hiện trong khoảng đó, kể cả khi đang ẩn trong Selection Pane."), 0, 5);
        var tab = new TabPage("Hình và mốc thời gian");
        tab.Controls.Add(panel);
        return tab;
    }

    private void ConfigureGrid()
    {
        _lines.Columns.Add(new DataGridViewTextBoxColumn
            { Name = "Text", HeaderText = "Lời thoại", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _lines.Columns.Add(new DataGridViewTextBoxColumn { Name = "Audio", HeaderText = "File giọng", Width = 330 });
        _lines.Columns.Add(new DataGridViewButtonColumn
            { Name = "BrowseAudio", HeaderText = "", Text = "Chọn…", UseColumnTextForButtonValue = true, Width = 75 });
        _lines.CellContentClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.ColumnIndex >= 0
                && _lines.Columns[e.ColumnIndex] is DataGridViewButtonColumn { Name: "BrowseAudio" })
                Run(() => ChooseAudio(e.RowIndex));
        };
    }

    private void LoadSlide()
    {
        if (!ConfirmDiscard()) return;
        var selection = PowerPointHost.CurrentSlide(_application);
        var settings = PowerPointHost.ReadSlide(selection.Slide);
        _loading = true;
        try
        {
            _slide = selection;
            _shape = null;
            _slideLabel.Text = $"{selection.PresentationName} — slide {selection.SlideIndex}";
            _shapeLabel.Text = "Chưa nạp hình.";
            _duration.Value = settings.MinimumDurationMs / 1000m;
            _captions.Checked = settings.Captions;
            _lines.Rows.Clear();
            foreach (var line in settings.Lines) _lines.Rows.Add(line.Text, line.AudioPath ?? "");
            SetShapeFields(new PowerPointShapeSettings());
            _slideDirty = false;
            _shapeDirty = false;
        }
        finally { _loading = false; }
        _status.Text = "Đã nạp slide. Chỉnh sửa rồi lưu cấu hình; nhớ lưu bài trình chiếu trong PowerPoint.";
    }

    private void SaveSlide()
    {
        var slide = RequireSlide();
        PowerPointHost.CheckSelection(_application, slide);
        _lines.EndEdit();
        var lines = new List<PowerPointLine>();
        foreach (DataGridViewRow row in _lines.Rows)
        {
            if (row.IsNewRow) continue;
            var text = Convert.ToString(row.Cells["Text"].Value, CultureInfo.CurrentCulture)?.Trim() ?? "";
            var audio = Convert.ToString(row.Cells["Audio"].Value, CultureInfo.CurrentCulture)?.Trim();
            if (text.Length == 0 && string.IsNullOrEmpty(audio)) continue;
            lines.Add(new PowerPointLine { Text = text, AudioPath = string.IsNullOrEmpty(audio) ? null : audio });
        }

        var settings = new PowerPointSlideSettings
        {
            MinimumDurationMs = decimal.ToInt32(_duration.Value * 1000),
            Captions = _captions.Checked,
            Lines = lines,
        };
        PowerPointHost.WriteSlide(slide.Slide, settings);
        _slideDirty = false;
        _status.Text = "Đã ghi cấu hình vào slide. Hãy lưu bài trình chiếu (Ctrl+S) để giữ lại.";
    }

    private void LoadShape()
    {
        if (_shapeDirty && !Confirm("Bỏ các mốc hình chưa lưu?")) return;
        var shape = PowerPointHost.CurrentShape(_application, RequireSlide());
        var settings = PowerPointHost.ReadShape(shape.Shape) ?? new PowerPointShapeSettings();
        _loading = true;
        try
        {
            _shape = shape;
            _shapeLabel.Text = $"{shape.Name} (ID {shape.Id})";
            SetShapeFields(settings);
            _shapeDirty = false;
        }
        finally { _loading = false; }
        _status.Text = "Đã nạp hình. Chỉnh mốc rồi bấm Lưu mốc cho hình.";
    }

    private void SaveShape()
    {
        var current = RequireSelectedShape();
        var settings = new PowerPointShapeSettings
        {
            Role = ((Choice<PowerPointLayerRole>)_role.SelectedItem!).Value,
            StartLine = _startLine.Value == 0 ? null : decimal.ToInt32(_startLine.Value),
            EndLine = _endLine.Value == 0 ? null : decimal.ToInt32(_endLine.Value),
            StartMs = ParseMilliseconds(_startMs.Text, "bắt đầu"),
            EndMs = ParseMilliseconds(_endMs.Text, "kết thúc"),
        };
        PowerPointHost.WriteShape(current.Shape, settings);
        _shapeDirty = false;
        _status.Text = "Đã ghi mốc vào hình. Hãy lưu bài trình chiếu (Ctrl+S) để giữ lại.";
    }

    private void ClearShape()
    {
        var current = RequireSelectedShape();
        if (!Confirm($"Bỏ mốc của hình '{current.Name}'?")) return;
        if (PowerPointHost.ReadShape(current.Shape) is not null) PowerPointHost.ClearShape(current.Shape);
        _loading = true;
        try { SetShapeFields(new PowerPointShapeSettings()); _shapeDirty = false; }
        finally { _loading = false; }
        _status.Text = "Đã bỏ mốc của hình. Hãy lưu bài trình chiếu (Ctrl+S) để giữ lại.";
    }

    private void ChooseAudio(int rowIndex)
    {
        var slide = RequireSlide();
        PowerPointHost.CheckSelection(_application, slide);
        using var dialog = new OpenFileDialog
        {
            Title = "Chọn file giọng cho câu thoại",
            Filter = "File âm thanh|*.wav;*.mp3;*.m4a;*.aac;*.wma;*.flac;*.ogg;*.opus|Tất cả file|*.*",
            CheckFileExists = true,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        dynamic presentation = slide.Presentation;
        var directory = (string)presentation.Path;
        _lines.Rows[rowIndex].Cells["Audio"].Value = string.IsNullOrWhiteSpace(directory)
            ? dialog.FileName
            : Path.GetRelativePath(directory, dialog.FileName);
    }

    private async Task ExportAsync()
    {
        if (_slideDirty || _shapeDirty)
        {
            MessageBox.Show(this, "Hãy lưu hoặc bỏ các thay đổi chưa lưu trong cửa sổ add-in trước khi xuất.",
                "Long Animation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        PowerPointSelection selected;
        try { selected = PowerPointHost.CurrentSlide(_application); }
        catch (Exception ex) { ShowError(ex); return; }
        using var dialog = new SaveFileDialog
        {
            Title = "Xuất video MP4",
            Filter = "Video MP4|*.mp4",
            DefaultExt = "mp4",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = Path.GetFileNameWithoutExtension(selected.PresentationName) + ".mp4",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        _export = new CancellationTokenSource();
        SetWorking(true);
        try
        {
            await Task.Yield();
            var progress = new Progress<PowerPointExportProgress>(UpdateProgress);
            var result = await new PowerPointExporter(_application).ExportAsync(
                selected.Presentation, dialog.FileName, ((Choice<int>)_resolution.SelectedItem!).Value,
                (int)_fps.SelectedItem!, progress, _export.Token);
            if (!IsDisposed && !_shutdown)
            {
                var warning = result.Warnings.Count == 0 ? "" : Environment.NewLine + Environment.NewLine
                    + "Lưu ý:" + Environment.NewLine + string.Join(Environment.NewLine, result.Warnings);
                MessageBox.Show(this, "Đã xuất: " + result.OutputPath + warning,
                    "Long Animation", MessageBoxButtons.OK, result.Warnings.Count == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            }
        }
        catch (OperationCanceledException)
        {
            if (!IsDisposed) _status.Text = "Đã hủy xuất video.";
        }
        catch (Exception ex)
        {
            if (!IsDisposed && !_shutdown) ShowError(ex);
        }
        finally
        {
            _export.Dispose();
            _export = null;
            if (!IsDisposed)
            {
                SetWorking(false);
                if (_closeAfterCancel) Close();
            }
        }
    }

    private void UpdateProgress(PowerPointExportProgress progress)
    {
        if (IsDisposed || _shutdown) return;
        _status.Text = progress.Message;
        _progress.Value = Math.Clamp(progress.Percent, 0, 100);
    }

    private void SetWorking(bool working)
    {
        _tabs.Enabled = !working;
        _loadSlide.Enabled = !working;
        _exportButton.Enabled = !working;
        _resolution.Enabled = !working;
        _fps.Enabled = !working;
        _cancelExport.Enabled = working;
        if (working) _progress.Value = 0;
    }

    private void OnEditorClosing(object? sender, FormClosingEventArgs e)
    {
        if (_shutdown) return;
        if (_export is not null)
        {
            _closeAfterCancel = true;
            _export.Cancel();
            _status.Text = "Đã yêu cầu hủy; cửa sổ sẽ đóng khi PowerPoint xử lý xong file tạm.";
            e.Cancel = true;
        }
        else if (!ConfirmDiscard()) e.Cancel = true;
    }

    private PowerPointSelection RequireSlide() =>
        _slide ?? throw new InvalidOperationException("Hãy nạp slide đang chọn trước.");

    private SelectedShape RequireSelectedShape()
    {
        var loaded = _shape ?? throw new InvalidOperationException("Hãy nạp hình đang chọn trước.");
        var current = PowerPointHost.CurrentShape(_application, RequireSlide());
        if (current.Id != loaded.Id)
            throw new InvalidOperationException("Hình đang chọn đã thay đổi. Hãy nạp lại hình trước khi lưu.");
        return current;
    }

    private void SetShapeFields(PowerPointShapeSettings settings)
    {
        _role.SelectedIndex = (int)settings.Role;
        _startLine.Value = settings.StartLine ?? 0;
        _endLine.Value = settings.EndLine ?? 0;
        _startMs.Text = settings.StartMs?.ToString(CultureInfo.InvariantCulture) ?? "";
        _endMs.Text = settings.EndMs?.ToString(CultureInfo.InvariantCulture) ?? "";
    }

    private static int? ParseMilliseconds(string text, string name)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        return int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? value
            : throw new InvalidOperationException($"Mốc {name} phải là số nguyên mili giây.");
    }

    private bool ConfirmDiscard() =>
        (!_slideDirty && !_shapeDirty) || Confirm("Bỏ các thay đổi chưa lưu trong cửa sổ Long Animation?");

    private bool Confirm(string message) =>
        MessageBox.Show(this, message, "Long Animation", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;

    private void MarkSlideDirty() { if (!_loading) _slideDirty = true; }
    private void MarkShapeDirty() { if (!_loading) _shapeDirty = true; }

    private void Run(Action action)
    {
        try { action(); }
        catch (Exception ex) { ShowError(ex); }
    }

    private void ShowError(Exception ex) =>
        MessageBox.Show(this, ex.Message, "Long Animation — lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);

    private void ShowGuide() => MessageBox.Show(this,
        "1. Chọn slide trong PowerPoint và bấm Nạp slide. Nhập từng câu thoại, chọn file giọng nếu có và lưu cấu hình slide.\n\n"
        + "2. Chọn một hình, chữ hoặc cả nhóm trong PowerPoint; mở tab Hình và mốc thời gian, nạp hình rồi đặt khoảng hiển thị theo câu hoặc mili giây.\n\n"
        + "3. Lưu bài trình chiếu bằng Ctrl+S. Chọn độ phân giải và Xuất MP4 bằng PowerPoint. Mỗi slide là một cảnh; mặc định 15 fps, không khẩu hình. Nếu hủy khi đang dựng, hãy chờ PowerPoint hoàn tất file tạm.\n\n"
        + "Slide ngang được thu vừa khung dọc, không tự bố trí lại. PowerPoint có thể làm tròn FPS/kích thước; giọng không được chuẩn hóa âm lượng. Animation, chuyển cảnh, âm thanh/video nhúng và nội dung liên kết không được dựng. Chỉ dùng media được phép.",
        "Hướng dẫn Long Animation", MessageBoxButtons.OK, MessageBoxIcon.Information);

    private static NumericUpDown AnchorNumber(string name) =>
        new() { Name = name, Minimum = 0, Maximum = 60, Width = 65 };

    private static ComboBox ChoiceBox(string name) =>
        new() { Name = name, DropDownStyle = ComboBoxStyle.DropDownList, Width = 180 };

    private static Button Button(string text, string name) =>
        new() { Text = text, Name = name, AutoSize = true, Padding = new Padding(4) };

    private static Label Hint(string text) => new() { Text = text, AutoSize = true, MaximumSize = new Size(900, 0), Padding = new Padding(0, 8, 0, 8) };

    private static FlowLayoutPanel Flow(params Control[] controls)
    {
        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true };
        flow.Controls.AddRange(controls);
        return flow;
    }

    private sealed record Choice<T>(string Label, T Value)
    {
        public override string ToString() => Label;
    }
}
