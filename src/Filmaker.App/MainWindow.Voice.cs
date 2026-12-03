using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using Filmaker.Core.Models;
using Filmaker.Core.Scripts;
using Filmaker.Core.Studio;
using Filmaker.Speech;

namespace Filmaker.App;

/// <summary>Voice tab: which edge-tts voice reads each speaker, and the state of every generated line.</summary>
public partial class MainWindow
{
    private readonly ObservableCollection<string> _voiceNames =
        ["", "vi-VN-HoaiMyNeural", "vi-VN-NamMinhNeural", "en-US-JennyNeural", "en-US-GuyNeural"];

    private readonly ObservableCollection<SpeakerVoiceRow> _speakerVoices = [];
    private readonly ObservableCollection<VoiceRow> _voiceRows = [];

    private void InitializeVoiceEditor()
    {
        DefaultVoiceBox.ItemsSource = _voiceNames;
        DefaultVoiceBox.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => MarkDirty()));

        var editable = new Style(typeof(ComboBox));
        editable.Setters.Add(new Setter(ComboBox.IsEditableProperty, true));
        SpeakerGrid.ItemsSource = _speakerVoices;
        SpeakerGrid.Columns.Add(new DataGridTextColumn
        {
            Header = "Người nói", Binding = new Binding(nameof(SpeakerVoiceRow.Speaker)), Width = 140, IsReadOnly = true,
        });
        SpeakerGrid.Columns.Add(new DataGridComboBoxColumn
        {
            Header = "Giọng riêng (để trống: dùng giọng mặc định)",
            ItemsSource = _voiceNames,
            TextBinding = new Binding(nameof(SpeakerVoiceRow.Voice)),
            EditingElementStyle = editable,
            Width = new DataGridLength(1, DataGridLengthUnitType.Star),
        });

        VoiceGrid.ItemsSource = _voiceRows;
        VoiceGrid.Columns.Add(new DataGridTextColumn { Header = "Câu", Binding = new Binding(nameof(VoiceRow.Key)), Width = 60 });
        VoiceGrid.Columns.Add(new DataGridTextColumn { Header = "Người nói", Binding = new Binding(nameof(VoiceRow.Speaker)), Width = 80 });
        VoiceGrid.Columns.Add(new DataGridTextColumn
        {
            Header = "Lời thoại", Binding = new Binding(nameof(VoiceRow.Text)), Width = new DataGridLength(1, DataGridLengthUnitType.Star),
        });
        VoiceGrid.Columns.Add(new DataGridTextColumn { Header = "Giọng", Binding = new Binding(nameof(VoiceRow.Voice)), Width = 160 });
        VoiceGrid.Columns.Add(new DataGridTextColumn { Header = "Tốc độ", Binding = new Binding(nameof(VoiceRow.Rate)), Width = 55 });
        VoiceGrid.Columns.Add(new DataGridTextColumn { Header = "Trạng thái", Binding = new Binding(nameof(VoiceRow.Status)), Width = 150 });
    }

    /// <summary>Loads the voice settings of the open story into the controls (discarding what the controls held).</summary>
    private void ShowVoiceSettings()
    {
        var wasLoading = _loading;
        _loading = true;
        try
        {
            _speakerVoices.Clear();
            var story = _document?.Story;
            DefaultVoiceBox.Text = story?.Voice?.Default ?? "";
            if (story is not null)
            {
                foreach (var speaker in story.Cast.Append(Story.Narrator).Concat(VoiceScript.Speakers(story)).Distinct(StringComparer.Ordinal))
                {
                    _speakerVoices.Add(new SpeakerVoiceRow
                    {
                        Speaker = speaker,
                        Voice = story.Voice?.Speakers?.GetValueOrDefault(speaker) ?? "",
                    });
                }
            }
        }
        finally
        {
            _loading = wasLoading;
        }

        RefreshVoiceRows();
    }

    private void CaptureVoiceSettings(ScriptDocument document)
    {
        SpeakerGrid.CommitEdit(DataGridEditingUnit.Row, exitEditingMode: true);
        var before = document.Story.Voice;
        document.SetVoices(DefaultVoiceBox.Text, _speakerVoices.ToDictionary(row => row.Speaker, row => row.Voice, StringComparer.Ordinal));
        if (!ReferenceEquals(before, document.Story.Voice))
        {
            MarkDirty();
        }
    }

    /// <summary>Recomputes the per-line table from the in-memory story and the files on disk.</summary>
    private void RefreshVoiceRows()
    {
        var selected = VoiceGrid.SelectedIndex;
        _voiceRows.Clear();
        if (_document is not { } document)
        {
            return;
        }

        if (!_loading)
        {
            CaptureVoiceSettings(document);
        }

        IReadOnlyList<VoiceLineResult> lines;
        try
        {
            lines = VoiceGenerator.Inspect(document.Story, document.StoryDirectory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppendLog("Không đọc được thư mục giọng: " + ex.Message + Environment.NewLine);
            return;
        }

        foreach (var result in lines)
        {
            var status = result.State switch
            {
                VoiceLineState.UpToDate => "Đã tạo",
                VoiceLineState.Stale => "Cần tạo lại (đã sửa)",
                VoiceLineState.Recorded => "File tự thu",
                _ => "Chưa có",
            };
            _voiceRows.Add(new VoiceRow(result.Line.Key, result.Line.Speaker, result.Line.Text,
                result.Line.Voice ?? "(chưa chọn giọng)", result.Line.Rate, status));
        }

        VoiceGrid.SelectedIndex = Math.Min(selected, _voiceRows.Count - 1);
    }

    private void MainTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, MainTabs) || _loading || _document is null)
        {
            return;
        }

        if (MainTabs.SelectedItem == ScriptTab)
        {
            return;
        }

        // Leaving the script tab: the other tabs work on what the editor currently holds.
        if (!CaptureScene())
        {
            MainTabs.SelectedItem = ScriptTab;
            return;
        }

        RefreshVoiceRows();
    }

    private void SceneTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, SceneTabs) || _loading || SceneTabs.SelectedItem != BeatTab || !CommitDialogue())
        {
            return;
        }

        try
        {
            RebuildBeats(ReadBeats());
        }
        catch (FormatException ex)
        {
            ShowError(ex.Message);
        }
    }

    private void VoiceGrid_CellEditEnding(object? sender, DataGridCellEditEndingEventArgs e)
    {
        if (e.EditAction == DataGridEditAction.Commit)
        {
            MarkDirty();
        }
    }

    private async void GenerateVoice_Click(object sender, RoutedEventArgs e)
    {
        // Typing in an editable combo box does not always raise a grid commit, so capture explicitly.
        if (_document is { } document)
        {
            CaptureVoiceSettings(document);
        }

        await StartActionAsync("voice");
    }

    private async void LoadVoices_Click(object sender, RoutedEventArgs e)
    {
        if (_operation is not null)
        {
            return;
        }

        LoadVoicesButton.IsEnabled = false;
        StatusText.Text = "Đang tải danh sách giọng từ edge-tts…";
        try
        {
            var language = _document?.Story.Language.Split('-')[0] ?? "vi";
            var voices = await Task.Run(async () =>
            {
                var command = await EdgeTtsCommand.LocateAsync(CancellationToken.None);
                return await new EdgeTtsClient(command).ListVoicesAsync(CancellationToken.None);
            });
            var current = DefaultVoiceBox.Text;
            _loading = true;
            try
            {
                _voiceNames.Clear();
                _voiceNames.Add("");
                foreach (var voice in voices
                             .OrderByDescending(voice => voice.Name.StartsWith(language + "-", StringComparison.OrdinalIgnoreCase))
                             .ThenBy(voice => voice.Name, StringComparer.OrdinalIgnoreCase))
                {
                    _voiceNames.Add(voice.Name);
                }

                DefaultVoiceBox.Text = current;
            }
            finally
            {
                _loading = false;
            }

            StatusText.Text = $"Đã tải {voices.Count} giọng; giọng {language} được xếp trước.";
        }
        catch (Exception ex) when (ex is EdgeTtsNotFoundException or EdgeTtsException)
        {
            StatusText.Text = "Không tải được danh sách giọng";
            ShowError(ex.Message);
        }
        finally
        {
            LoadVoicesButton.IsEnabled = true;
        }
    }

    private void PlayVoice_Click(object sender, RoutedEventArgs e)
    {
        if (_document is not { } document || VoiceGrid.SelectedItem is not VoiceRow row)
        {
            ShowError("Hãy chọn một câu trong bảng.");
            return;
        }

        TryOpen(() =>
        {
            var scene = row.Key[..row.Key.LastIndexOf('-')];
            var relative = AssetConventions.Find(document.StoryDirectory, AssetConventions.VoiceFolder, row.Key, AssetConventions.AudioExtensions)
                ?? AssetConventions.Find(document.StoryDirectory, AssetConventions.VoiceFolder, scene, AssetConventions.AudioExtensions)
                ?? throw new FileNotFoundException("Câu này chưa có file giọng.");
            return AssetConventions.ToFullPath(document.StoryDirectory, relative);
        });
    }

    private void OpenVoiceFolder_Click(object sender, RoutedEventArgs e) => TryOpen(() =>
    {
        var directory = AssetConventions.ToFullPath(StoryDirectory(), AssetConventions.VoiceFolder);
        Directory.CreateDirectory(directory);
        return directory;
    });
}
