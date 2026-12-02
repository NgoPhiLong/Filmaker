using System.ComponentModel;
using System.Diagnostics;
using LongAnimation.Cli;
using LongAnimation.Core.Studio;
using LongAnimation.Media;

namespace LongAnimation.Desktop;

internal sealed class MainForm : Form
{
    private StudioCatalog _catalog;
    private readonly ComboBox _story = new() { Name = "Story", DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly Label _studioLabel = new() { AutoSize = true };
    private readonly Label _storyState = new() { AutoSize = true };
    private readonly Label _status = new() { Name = "Status", Text = "Sẵn sàng", AutoSize = true };
    private readonly RichTextBox _log = new() { Name = "Log", Dock = DockStyle.Fill, ReadOnly = true, WordWrap = false, Font = new Font("Consolas", 10), BackColor = Color.FromArgb(245, 245, 245) };
    private readonly CheckBox _noFileCheck = Check("Bỏ qua kiểm tra file tham chiếu");
    private readonly CheckBox _compose = Check("Tự ghép nhân vật và bối cảnh");
    private readonly CheckBox _placeholders = Check("Dùng ảnh tạm khi chưa có ảnh/clip");
    private readonly CheckBox _keepWork = Check("Giữ thư mục làm việc để kiểm tra");
    private readonly TextBox _music = new() { Name = "Music", Dock = DockStyle.Fill };
    private readonly TextBox _output = new() { Name = "Output", Dock = DockStyle.Fill };
    private readonly ComboBox _preset = new() { Name = "Preset", DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly NumericUpDown _crf = new() { Name = "Crf", Minimum = 0, Maximum = 51, Value = 18, Dock = DockStyle.Fill };
    private readonly Button _chooseStudio = Button("Chọn studio…");
    private readonly Button _refresh = Button("Tải lại");
    private readonly Button _openStory = Button("Mở thư mục story");
    private readonly Button _editLayers = Button("Chỉnh timeline nhiều lớp…");
    private readonly Button _showPrompts = Button("Xem prompts");
    private readonly Button _cancel = Button("Hủy tác vụ");
    private readonly Button _openVideo = Button("Mở video");
    private readonly Button _openOutput = Button("Mở thư mục video");
    private readonly List<Button> _actions = [];
    private readonly List<Control> _inputs = [];
    private CancellationTokenSource? _cancellation;
    private Task? _operation;
    private string? _videoPath;
    private bool _refreshing;
    private bool _closing;
    private bool _allowClose;

    public MainForm(string studioPath)
    {
        _catalog = new StudioCatalog(studioPath);
        Text = "Long Animation Studio";
        Name = "Studio";
        StartPosition = FormStartPosition.CenterScreen;
        Width = 1280;
        Height = 900;
        MinimumSize = new Size(1000, 700);
        AutoScaleMode = AutoScaleMode.Dpi;
        _preset.Items.AddRange(RenderOptions.Presets.Select(value => (object)value).ToArray());
        _preset.SelectedItem = "medium";
        var help = Button("Hướng dẫn sử dụng");
        help.Name = "Help";
        help.Click += (_, _) => ShowText("Hướng dẫn sử dụng", UsageGuide.Text);
        _chooseStudio.Click += (_, _) => ChooseStudio();
        _refresh.Click += (_, _) => ReloadStoriesSafely();
        _openStory.Click += (_, _) => OpenStoryFolder();
        _editLayers.Name = "EditLayers";
        _editLayers.Click += (_, _) => EditLayers();
        _showPrompts.Click += (_, _) => ShowPrompts();
        _cancel.Click += (_, _) => { _cancellation?.Cancel(); _status.Text = "Đã yêu cầu hủy…"; _cancel.Enabled = false; };
        _openVideo.Click += (_, _) => OpenVideo();
        _openOutput.Click += (_, _) => OpenVideoFolder();
        _story.SelectedIndexChanged += (_, _) =>
        {
            if (!_refreshing) _videoPath = null;
            UpdateStoryState();
        };

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 3 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.Controls.Add(Flow(_chooseStudio, _refresh, _openStory, help), 0, 0);
        root.Controls.Add(Stack(_studioLabel, Field("Story", _story), _storyState), 0, 1);

        var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 43));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 57));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var workflow = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        var musicBrowse = Button("Chọn…");
        musicBrowse.Click += (_, _) => ChooseMusic();
        var outputBrowse = Button("Chọn…");
        outputBrowse.Click += (_, _) => ChooseOutput();
        var prepare = Group("1. Chuẩn bị nội dung",
            _noFileCheck,
            Flow(ActionButton("Kiểm tra studio", "validate-studio"), ActionButton("Kiểm tra story", "validate-story")),
            Flow(ActionButton("Tạo prompts", "prompts"), _showPrompts));
        var render = Group("2. Dựng video",
            _editLayers,
            _compose, _placeholders,
            Hint("Chế độ nhiều lớp ưu tiên hơn tự ghép và ảnh tạm. Không tạo khẩu hình. Thoại chưa thu sẽ không có tiếng."),
            Field("Nhạc nền (đường dẫn tuyệt đối hoặc tương đối với story)", _music, musicBrowse),
            Field("MP4 xuất ra (để trống: output\\<story-id>.mp4)", _output, outputBrowse),
            Field("Preset x264", _preset), Field("CRF (0–51; càng nhỏ càng nét)", _crf), _keepWork,
            Flow(ActionButton("Dựng timeline", "build-timeline"), ActionButton("Render timeline", "render")),
            Flow(ActionButton("Tạo video", "produce")));
        workflow.Controls.Add(Stack(prepare, render));
        _inputs.AddRange([_noFileCheck, _compose, _placeholders, _music, musicBrowse, _output, outputBrowse, _preset, _crf, _keepWork]);
        body.Controls.Add(workflow, 0, 0);
        var monitor = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12, 0, 0, 0), ColumnCount = 1, RowCount = 3 };
        monitor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        monitor.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        monitor.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        monitor.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        monitor.Controls.Add(Flow(new Label { Text = "Nhật ký:", AutoSize = true }, _status), 0, 0);
        monitor.Controls.Add(_log, 0, 1);
        monitor.Controls.Add(Flow(_cancel, _openVideo, _openOutput), 0, 2);
        body.Controls.Add(monitor, 1, 0);
        root.Controls.Add(body, 0, 2);
        Controls.Add(root);
        Shown += (_, _) => ReloadStoriesSafely();
        FormClosing += StopAsync;
    }

    private StoryEntry? SelectedStory => (_story.SelectedItem as StoryChoice)?.Entry;

    private Button ActionButton(string text, string action)
    {
        var button = Button(text);
        button.Name = action;
        button.Tag = action;
        button.Click += (_, _) => StartAction(action);
        _actions.Add(button);
        return button;
    }

    private async void StartAction(string action)
    {
        if (_operation is not null || _closing) return;
        _operation = RunActionAsync(action);
        await _operation;
        _operation = null;
    }

    private async Task RunActionAsync(string action)
    {
        try
        {
            var request = new StudioCommandRequest(action, SelectedStory?.Path,
                _noFileCheck.Checked, _placeholders.Checked, _music.Text, _output.Text,
                _keepWork.Checked, _preset.SelectedItem as string, decimal.ToInt32(_crf.Value), _compose.Checked);
            var command = StudioCommandRunner.Parse(request, _catalog);
            if (action == "render" && SelectedStory is { } selected)
            {
                var storyPath = _catalog.ResolveStory(selected.Path);
                var timelinePath = Path.Combine(Path.GetDirectoryName(storyPath)!, "timeline.json");
                if (File.Exists(timelinePath) && File.GetLastWriteTimeUtc(storyPath) > File.GetLastWriteTimeUtc(timelinePath)
                    && MessageBox.Show(this, "Story đã thay đổi sau khi dựng timeline. Render vẫn dùng timeline cũ. Tiếp tục?",
                        Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            }
            if (action is "render" or "produce"
                && MessageBox.Show(this, "Video đích sẽ bị ghi đè nếu đã tồn tại. Tiếp tục?", Text,
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;

            _log.Clear();
            _videoPath = null;
            _status.Text = "Đang chạy…";
            using var cancellation = new CancellationTokenSource();
            _cancellation = cancellation;
            SetControls();
            using var writer = new CallbackTextWriter(AppendLog);
            var output = new ConsoleOutput(writer, interactive: false);
            int code;
            try
            {
                code = await Task.Run(() => StudioCommandRunner.ExecuteAsync(command, output, cancellation.Token));
                cancellation.Token.ThrowIfCancellationRequested();
            }
            finally
            {
                output.EndStatus();
            }

            _videoPath = code == ExitCodes.Ok ? StudioCommandRunner.GetVideoPath(command) : null;
            _status.Text = code == ExitCodes.Ok ? "Hoàn thành" : code == ExitCodes.Cancelled ? "Đã hủy" : "Thất bại";
        }
        catch (OperationCanceledException)
        {
            _status.Text = "Đã hủy";
            AppendLog(Environment.NewLine + "Đã hủy tác vụ." + Environment.NewLine);
        }
        catch (Exception ex)
        {
            _status.Text = "Thất bại";
            AppendLog(Environment.NewLine + "Lỗi: " + ex.Message + Environment.NewLine);
            if (ex is RenderException { WorkDirectory: { } work } && Directory.Exists(work))
            {
                AppendLog("Thư mục làm việc được giữ lại: " + work + Environment.NewLine);
            }

            if (!_closing) ShowError(ex);
        }
        finally
        {
            _cancellation = null;
            ReloadStoriesSafely();
            SetControls();
        }
    }

    private async void StopAsync(object? sender, FormClosingEventArgs e)
    {
        if (_allowClose || _operation is null || _operation.IsCompleted) return;
        e.Cancel = true;
        if (_closing) return;
        _closing = true;
        _status.Text = "Đang hủy tác vụ để đóng ứng dụng…";
        _cancellation?.Cancel();
        await _operation;
        _allowClose = true;
        Close();
    }

    private void AppendLog(string text)
    {
        if (IsDisposed || Disposing) return;
        if (InvokeRequired)
        {
            BeginInvoke(() => AppendLog(text));
            return;
        }

        _log.AppendText(text);
        if (_log.TextLength > 256_000)
        {
            _log.Select(0, _log.TextLength - 256_000);
            _log.SelectedText = "";
        }

        _log.SelectionStart = _log.TextLength;
        _log.ScrollToCaret();
    }

    private void ReloadStoriesSafely()
    {
        try
        {
            ReloadStories(_catalog);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppendLog("Không tải được danh sách story: " + ex.Message + Environment.NewLine);
            if (!_closing) ShowError(ex);
        }
    }

    private void ReloadStories(StudioCatalog catalog)
    {
        var sameStudio = catalog.Root == _catalog.Root;
        var selected = sameStudio ? SelectedStory?.Path : null;
        var entries = catalog.List();
        _catalog = catalog;
        if (!sameStudio) _videoPath = null;
        _refreshing = true;
        _story.BeginUpdate();
        try
        {
            _story.Items.Clear();
            foreach (var entry in entries) _story.Items.Add(new StoryChoice(entry));
            _story.SelectedIndex = entries.ToList().FindIndex(entry => entry.Path == selected);
            if (_story.SelectedIndex < 0 && entries.Count > 0) _story.SelectedIndex = 0;
            if (SelectedStory?.Path != selected) _videoPath = null;
        }
        finally
        {
            _story.EndUpdate();
            _refreshing = false;
        }

        _studioLabel.Text = "Studio: " + _catalog.Root;
        UpdateStoryState();
    }

    private void UpdateStoryState()
    {
        _storyState.Text = SelectedStory is { } story
            ? $"{(story.HasPrompts ? "Đã có prompts" : "Chưa có prompts")} · {(story.HasTimeline ? "Đã có timeline" : "Chưa có timeline")}"
            : "Chưa có story. Thêm story.json vào studio rồi chọn Tải lại.";
        SetControls();
    }

    private void SetControls()
    {
        var busy = _cancellation is not null || _closing;
        foreach (var button in _actions) button.Enabled = !busy && (button.Tag as string == "validate-studio" || SelectedStory is not null);
        foreach (var input in _inputs) input.Enabled = !busy;
        _story.Enabled = !busy && _story.Items.Count > 0;
        _chooseStudio.Enabled = _refresh.Enabled = !busy;
        _openStory.Enabled = _showPrompts.Enabled = !busy && SelectedStory is not null;
        _editLayers.Enabled = !busy && SelectedStory is not null;
        _cancel.Enabled = busy && !_closing;
        _openVideo.Enabled = _openOutput.Enabled = !busy && _videoPath is not null;
    }

    private void ChooseStudio()
    {
        using var dialog = new FolderBrowserDialog { Description = "Chọn thư mục studio chứa brand\\brand.json", InitialDirectory = _catalog.Root };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            ReloadStories(new StudioCatalog(dialog.SelectedPath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ShowError(ex);
        }
    }

    private string StoryDirectory() => Path.GetDirectoryName(_catalog.ResolveStory(SelectedStory?.Path))!;

    private void EditLayers()
    {
        try
        {
            using var editor = new LayeredEditor(_catalog.ResolveStory(SelectedStory?.Path), _catalog.Root);
            if (editor.ShowDialog(this) == DialogResult.OK)
            {
                _videoPath = null;
                ReloadStoriesSafely();
                _status.Text = "Đã lưu story; cần dựng lại timeline";
                SetControls();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            ShowError(ex);
        }
    }

    private void ChooseMusic()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Chọn nhạc nền",
            Filter = "Âm thanh|*.wav;*.mp3;*.m4a;*.aac;*.ogg;*.flac|Mọi file|*.*",
            InitialDirectory = _catalog.Root,
        };
        if (dialog.ShowDialog(this) == DialogResult.OK) _music.Text = dialog.FileName;
    }

    private void ChooseOutput()
    {
        using var dialog = new SaveFileDialog { Title = "Chọn file MP4 xuất ra", Filter = "Video MP4|*.mp4", DefaultExt = "mp4", FileName = "video.mp4", InitialDirectory = _catalog.Root };
        if (dialog.ShowDialog(this) == DialogResult.OK) _output.Text = dialog.FileName;
    }

    private void ShowPrompts()
    {
        try
        {
            var path = Path.Combine(StoryDirectory(), "prompts.md");
            if (!File.Exists(path)) throw new FileNotFoundException("Chưa có prompts.md. Hãy chọn Tạo prompts trước.");
            ShowText("Prompts và kịch bản thu giọng", File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            ShowError(ex);
        }
    }

    private void OpenStoryFolder()
    {
        try { OpenPath(StoryDirectory()); }
        catch (Exception ex) when (ex is ArgumentException or IOException or Win32Exception or InvalidOperationException) { ShowError(ex); }
    }

    private void OpenVideo()
    {
        try
        {
            if (_videoPath is null || !File.Exists(_videoPath)) throw new FileNotFoundException("Không tìm thấy video đã xuất.");
            OpenPath(_videoPath);
        }
        catch (Exception ex) when (ex is IOException or Win32Exception or InvalidOperationException) { ShowError(ex); }
    }

    private void OpenVideoFolder()
    {
        try
        {
            if (_videoPath is null) throw new InvalidOperationException("Chưa có video đã xuất.");
            var directory = Path.GetDirectoryName(_videoPath)!;
            if (!Directory.Exists(directory)) throw new DirectoryNotFoundException("Không tìm thấy thư mục video.");
            OpenPath(directory);
        }
        catch (Exception ex) when (ex is IOException or Win32Exception or InvalidOperationException) { ShowError(ex); }
    }

    private void ShowError(Exception exception) =>
        MessageBox.Show(this, exception.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);

    private void ShowText(string title, string content)
    {
        using var dialog = new TextDialog(title, content);
        dialog.ShowDialog(this);
    }

    private static void OpenPath(string path) => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
    private static Button Button(string text) => new() { Text = text, AutoSize = true, Padding = new Padding(8, 3, 8, 3) };
    private static CheckBox Check(string text) => new() { Text = text, AutoSize = true };
    private static Label Hint(string text) => new() { Text = text, AutoSize = true, MaximumSize = new Size(450, 0), ForeColor = Color.DimGray };

    private static FlowLayoutPanel Flow(params Control[] controls)
    {
        var panel = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top, WrapContents = true, MaximumSize = new Size(560, 0) };
        panel.Controls.AddRange(controls);
        return panel;
    }

    private static TableLayoutPanel Stack(params Control[] controls)
    {
        var panel = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Top, ColumnCount = 1, RowCount = controls.Length, Padding = new Padding(0, 4, 0, 4) };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (var row = 0; row < controls.Length; row++)
        {
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            controls[row].Dock = DockStyle.Top;
            panel.Controls.Add(controls[row], 0, row);
        }

        return panel;
    }

    private static GroupBox Group(string title, params Control[] controls)
    {
        var group = new GroupBox { Text = title, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(12) };
        group.Controls.Add(Stack(controls));
        return group;
    }

    private static TableLayoutPanel Field(string label, Control input, Button? browse = null)
    {
        var panel = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Top, ColumnCount = 2, RowCount = 2 };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var caption = new Label { Text = label, AutoSize = true };
        panel.Controls.Add(caption, 0, 0);
        panel.SetColumnSpan(caption, 2);
        panel.Controls.Add(input, 0, 1);
        if (browse is not null) panel.Controls.Add(browse, 1, 1);
        return panel;
    }

    private sealed record StoryChoice(StoryEntry Entry)
    {
        public override string ToString() => $"{Entry.Title} — {Entry.Path}";
    }
}
