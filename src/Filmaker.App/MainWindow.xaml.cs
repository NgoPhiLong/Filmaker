using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Filmaker.Cli;
using Filmaker.Core.Studio;
using Filmaker.Media;
using Filmaker.Speech;
using Microsoft.Win32;

namespace Filmaker.App;

/// <summary>Shell: studio/story selection, pipeline actions and the log. Editors live in the other partial files.</summary>
public partial class MainWindow : Window
{
    private const int MaxLogLength = 256_000;

    private StudioCatalog _catalog;
    private CancellationTokenSource? _cancellation;
    private Task? _operation;
    private string? _videoPath;
    private string? _storyPath;
    private bool _refreshing;
    private bool _closing;
    private bool _allowClose;

    public MainWindow(string studioPath)
    {
        _catalog = new StudioCatalog(studioPath);
        InitializeComponent();
        foreach (var preset in RenderOptions.Presets)
        {
            PresetBox.Items.Add(preset);
        }

        PresetBox.SelectedItem = "medium";
        InitializeScriptEditor();
        InitializeVoiceEditor();
    }

    private StoryEntry? SelectedStory => (StoryBox.SelectedItem as Choice<StoryEntry>)?.Value;

    private bool Busy => _cancellation is not null || _closing;

    private void Window_Loaded(object sender, RoutedEventArgs e) => ReloadStoriesSafely();

    private void ChooseStudio_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmDiscard())
        {
            return;
        }

        var dialog = new OpenFolderDialog { Title = "Chọn thư mục studio chứa brand\\brand.json", InitialDirectory = _catalog.Root };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            var catalog = new StudioCatalog(dialog.FolderName);
            _storyPath = null;
            _videoPath = null;
            ReloadStories(catalog);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ShowError(ex.Message);
        }
    }

    private void Reload_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmDiscard())
        {
            return;
        }

        _storyPath = null;
        ReloadStoriesSafely();
    }

    private void StoryBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_refreshing)
        {
            return;
        }

        if (!ConfirmDiscard())
        {
            _refreshing = true;
            StoryBox.SelectedItem = e.RemovedItems.Count > 0 ? e.RemovedItems[0] : null;
            _refreshing = false;
            return;
        }

        _videoPath = null;
        OpenSelectedStory();
    }

    private void ReloadStoriesSafely()
    {
        try
        {
            ReloadStories(_catalog);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppendLog("Không tải được danh sách kịch bản: " + ex.Message + Environment.NewLine);
            if (!_closing)
            {
                ShowError(ex.Message);
            }
        }
    }

    /// <summary>Refreshes the story list, keeping the selection; the open document is only reloaded when the story changes.</summary>
    private void ReloadStories(StudioCatalog catalog)
    {
        var sameStudio = catalog.Root == _catalog.Root;
        var selected = sameStudio ? SelectedStory?.Path : null;
        var entries = catalog.List();
        _catalog = catalog;
        _refreshing = true;
        try
        {
            StoryBox.Items.Clear();
            foreach (var entry in entries)
            {
                StoryBox.Items.Add(new Choice<StoryEntry>($"{entry.Title} — {entry.Path}", entry));
            }

            var index = entries.ToList().FindIndex(entry => entry.Path == selected);
            StoryBox.SelectedIndex = index >= 0 ? index : entries.Count > 0 ? 0 : -1;
        }
        finally
        {
            _refreshing = false;
        }

        StudioLabel.Text = "Studio: " + _catalog.Root
            + (entries.Count == 0 ? " — chưa có kịch bản; thêm thư mục chứa story.json rồi chọn Tải lại." : "");
        OpenSelectedStory();
    }

    private void OpenSelectedStory()
    {
        var path = SelectedStory is { } story ? Path.Combine(_catalog.Root, story.Path) : null;
        if (!string.Equals(path, _storyPath, StringComparison.OrdinalIgnoreCase))
        {
            _storyPath = path;
            LoadDocument(path);
        }

        UpdateControls();
    }

    private void UpdateControls()
    {
        var busy = Busy;
        var hasStory = SelectedStory is not null;
        var hasDocument = _document is not null;
        ChooseStudioButton.IsEnabled = ReloadButton.IsEnabled = !busy;
        StoryBox.IsEnabled = !busy && StoryBox.Items.Count > 0;
        OpenStoryFolderButton.IsEnabled = hasStory;
        ScriptPanel.IsEnabled = !busy && hasStory;
        SceneEditor.IsEnabled = hasDocument;
        SaveButton.IsEnabled = RevertButton.IsEnabled = hasDocument;
        VoicePanel.IsEnabled = !busy && hasDocument;
        RenderPanel.IsEnabled = !busy;
        foreach (var button in new[] { ValidateStoryButton, PromptsButton, ShowPromptsButton, BuildButton, RenderButton, ProduceButton })
        {
            button.IsEnabled = hasStory;
        }

        CancelButton.IsEnabled = _cancellation is not null && !_closing;
        BusyBar.IsIndeterminate = _cancellation is not null;
        OpenVideoButton.IsEnabled = OpenVideoFolderButton.IsEnabled = !busy && _videoPath is not null;
        Title = "Filmaker" + (SelectedStory is { } story ? $" — {story.Title}" : "") + (_dirty ? " *" : "");
    }

    private async void Action_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string action })
        {
            await StartActionAsync(action);
        }
    }

    private async Task StartActionAsync(string action)
    {
        if (_operation is not null || _closing)
        {
            return;
        }

        _operation = RunActionAsync(action);
        try
        {
            await _operation;
        }
        finally
        {
            _operation = null;
        }
    }

    private async Task RunActionAsync(string action)
    {
        try
        {
            // The pipeline reads story.json from disk, so pending edits must be saved first.
            if (action != "validate-studio" && !EnsureSaved())
            {
                return;
            }

            if (!int.TryParse(CrfBox.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var crf))
            {
                throw new ArgumentException("CRF phải là số nguyên từ 0 đến 51.");
            }

            var request = new StudioCommandRequest(action, SelectedStory?.Path,
                NoFileCheck.IsChecked == true, PlaceholdersCheck.IsChecked == true, MusicBox.Text, OutputBox.Text,
                KeepWorkCheck.IsChecked == true, PresetBox.SelectedItem as string, crf, ComposeCheck.IsChecked == true,
                OverwriteVoiceCheck.IsChecked == true);
            var command = StudioCommandRunner.Parse(request, _catalog);
            if (action == "render" && _storyPath is { } storyPath)
            {
                var timelinePath = Path.Combine(Path.GetDirectoryName(storyPath)!, "timeline.json");
                if (File.Exists(timelinePath) && File.GetLastWriteTimeUtc(storyPath) > File.GetLastWriteTimeUtc(timelinePath)
                    && MessageBox.Show(this, "Kịch bản đã thay đổi sau khi dựng timeline. Render vẫn dùng timeline cũ. Tiếp tục?",
                        "Filmaker", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                {
                    return;
                }
            }

            if (action is "render" or "produce"
                && MessageBox.Show(this, "Video và phụ đề đích sẽ bị ghi đè nếu đã tồn tại. Tiếp tục?", "Filmaker",
                    MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
            {
                return;
            }

            LogBox.Clear();
            _videoPath = null;
            StatusText.Text = "Đang chạy…";
            using var cancellation = new CancellationTokenSource();
            _cancellation = cancellation;
            UpdateControls();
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
            StatusText.Text = code == ExitCodes.Ok ? "Hoàn thành" : code == ExitCodes.Cancelled ? "Đã hủy" : "Thất bại";
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Đã hủy";
            AppendLog(Environment.NewLine + "Đã hủy tác vụ." + Environment.NewLine);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or InvalidOperationException
                                       or FfmpegNotFoundException or EdgeTtsNotFoundException or EdgeTtsException or RenderException)
        {
            StatusText.Text = "Thất bại";
            AppendLog(Environment.NewLine + "Lỗi: " + ex.Message + Environment.NewLine);
            if (ex is RenderException { WorkDirectory: { } work } && Directory.Exists(work))
            {
                AppendLog("Thư mục làm việc được giữ lại: " + work + Environment.NewLine);
            }

            if (!_closing)
            {
                ShowError(ex.Message);
            }
        }
        finally
        {
            _cancellation = null;
            if (!_closing)
            {
                ReloadStoriesSafely();
                RefreshVoiceRows();
            }

            UpdateControls();
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        _cancellation?.Cancel();
        StatusText.Text = "Đã yêu cầu hủy…";
        CancelButton.IsEnabled = false;
    }

    private async void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_allowClose)
        {
            return;
        }

        if (_operation is null || _operation.IsCompleted)
        {
            e.Cancel = !ConfirmDiscard();
            return;
        }

        e.Cancel = true;
        if (_closing)
        {
            return;
        }

        _closing = true;
        StatusText.Text = "Đang hủy tác vụ để đóng ứng dụng…";
        UpdateControls();
        _cancellation?.Cancel();
        try
        {
            await _operation;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // RunActionAsync already reported it.
        }

        _allowClose = true;
        Close();
    }

    private void AppendLog(string text)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => AppendLog(text));
            return;
        }

        LogBox.AppendText(text);
        if (LogBox.Text.Length > MaxLogLength)
        {
            LogBox.Text = LogBox.Text[^MaxLogLength..];
        }

        LogBox.ScrollToEnd();
    }

    private void ChooseMusic_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Chọn nhạc nền",
            Filter = "Âm thanh|*.wav;*.mp3;*.m4a;*.aac;*.ogg;*.flac|Mọi file|*.*",
            InitialDirectory = _catalog.Root,
        };
        if (dialog.ShowDialog(this) == true)
        {
            MusicBox.Text = dialog.FileName;
        }
    }

    private void ChooseOutput_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Chọn file MP4 xuất ra",
            Filter = "Video MP4|*.mp4",
            DefaultExt = "mp4",
            FileName = "video.mp4",
            InitialDirectory = _catalog.Root,
        };
        if (dialog.ShowDialog(this) == true)
        {
            OutputBox.Text = dialog.FileName;
        }
    }

    private void ShowPrompts_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var path = Path.Combine(StoryDirectory(), "prompts.md");
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("Chưa có prompts.md. Hãy chọn Tạo prompts vẽ ảnh trước.");
            }

            ShowText("Prompts vẽ ảnh và kịch bản thu giọng", File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ShowError(ex.Message);
        }
    }

    private void Help_Click(object sender, RoutedEventArgs e) => ShowText("Hướng dẫn sử dụng Filmaker", UsageGuide.Text);

    private void OpenStoryFolder_Click(object sender, RoutedEventArgs e) => TryOpen(StoryDirectory);

    private void OpenVideo_Click(object sender, RoutedEventArgs e) => TryOpen(() =>
        _videoPath is not null && File.Exists(_videoPath) ? _videoPath : throw new FileNotFoundException("Không tìm thấy video đã xuất."));

    private void OpenVideoFolder_Click(object sender, RoutedEventArgs e) => TryOpen(() =>
        _videoPath is not null && Path.GetDirectoryName(_videoPath) is { } directory && Directory.Exists(directory)
            ? directory
            : throw new DirectoryNotFoundException("Không tìm thấy thư mục video."));

    private string StoryDirectory() =>
        Path.GetDirectoryName(_storyPath ?? throw new InvalidOperationException("Hãy chọn một kịch bản."))!;

    private void TryOpen(Func<string> path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path()) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is IOException or Win32Exception or InvalidOperationException)
        {
            ShowError(ex.Message);
        }
    }

    private void ShowError(string message) =>
        MessageBox.Show(this, message, "Filmaker — lỗi", MessageBoxButton.OK, MessageBoxImage.Error);

    private void ShowText(string title, string content)
    {
        var window = new Window
        {
            Title = title,
            Owner = this,
            Width = 900,
            Height = 720,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new TextBox
            {
                Text = content,
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalContentAlignment = VerticalAlignment.Top,
                FontFamily = new System.Windows.Media.FontFamily("Consolas"),
                FontSize = 13,
                Margin = new Thickness(0),
                Padding = new Thickness(12),
                BorderThickness = new Thickness(0),
            },
        };
        window.ShowDialog();
    }
}
