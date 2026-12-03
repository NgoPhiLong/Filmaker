using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Filmaker.Core.Models;
using Filmaker.Core.Scripts;
using Filmaker.Core.Studio;
using Microsoft.Win32;

namespace Filmaker.App;

/// <summary>Script editor: story settings, scenes, dialogue and the layered presentation of each scene.</summary>
public partial class MainWindow
{
    private const string NoCharacter = "(không có)";
    private const string Shown = "Hiện";
    private const string Hidden = "Ẩn";

    private static readonly string[] Positions = ["", .. Enum.GetValues<StagePosition>().Select(Snake)];

    private static readonly Dictionary<LayerEntrance, string> EntranceLabels = new()
    {
        [LayerEntrance.Fade] = "Mờ dần",
        [LayerEntrance.SlideLeft] = "Trượt sang trái",
        [LayerEntrance.SlideRight] = "Trượt sang phải",
        [LayerEntrance.SlideUp] = "Trượt lên",
        [LayerEntrance.SlideDown] = "Trượt xuống",
        [LayerEntrance.Pop] = "Phóng to",
        [LayerEntrance.Move] = "Di chuyển",
    };

    private static readonly Dictionary<LayerExit, string> ExitLabels = new()
    {
        [LayerExit.Fade] = "Mờ dần",
        [LayerExit.SlideLeft] = "Trượt sang trái",
        [LayerExit.SlideRight] = "Trượt sang phải",
        [LayerExit.SlideUp] = "Trượt lên",
        [LayerExit.SlideDown] = "Trượt xuống",
    };

    private static readonly string[] BeatEntrances = ["", .. EntranceLabels.Values];
    private static readonly string[] ElementEntrances = ["", .. EntranceLabels.Where(pair => pair.Key != LayerEntrance.Move).Select(pair => pair.Value)];
    private static readonly string[] Exits = ["", .. ExitLabels.Values];

    private readonly ObservableCollection<DialogueRow> _dialogue = [];
    private readonly ObservableCollection<BeatRow> _beats = [];
    private readonly ObservableCollection<ElementRow> _elements = [];
    private readonly ObservableCollection<string> _speakers = [];
    private readonly ObservableCollection<string> _poses = [];
    private readonly ObservableCollection<string> _expressions = [];
    private readonly Dictionary<string, string> _imports = new(StringComparer.Ordinal);

    private ScriptDocument? _document;
    private int _sceneIndex = -1;
    private bool _loading;
    private bool _dirty;
    private bool _sceneDirty;

    private void InitializeScriptEditor()
    {
        foreach (var fps in new[] { 12, 15, 24, 25, 30, 50, 60 })
        {
            FpsBox.Items.Add(fps);
        }

        foreach (var beat in Enum.GetValues<Beat>())
        {
            BeatBox.Items.Add(new Choice<Beat>(Snake(beat), beat));
        }

        foreach (var camera in Enum.GetValues<CameraShot>())
        {
            CameraBox.Items.Add(new Choice<CameraShot>(Snake(camera), camera));
        }

        foreach (var position in Positions)
        {
            PositionBox.Items.Add(position);
        }

        BackgroundModeBox.Items.Add(new Choice<PresentationBackground>("Tự chọn", PresentationBackground.Auto));
        BackgroundModeBox.Items.Add(new Choice<PresentationBackground>("Màu đơn giản", PresentationBackground.Plain));
        BackgroundModeBox.Items.Add(new Choice<PresentationBackground>("Bối cảnh studio", PresentationBackground.Design));
        BackgroundModeBox.Items.Add(new Choice<PresentationBackground>("Ảnh hoặc clip", PresentationBackground.Media));

        DialogueGrid.ItemsSource = _dialogue;
        DialogueGrid.Columns.Add(Combo("Người nói", nameof(DialogueRow.Speaker), _speakers, 90));
        DialogueGrid.Columns.Add(Text("Lời thoại", nameof(DialogueRow.Text), new DataGridLength(2, DataGridLengthUnitType.Star)));
        DialogueGrid.Columns.Add(Text("Phụ đề thay thế", nameof(DialogueRow.Caption), new DataGridLength(1, DataGridLengthUnitType.Star)));
        DialogueGrid.Columns.Add(Text("Cách đọc", nameof(DialogueRow.Delivery), new DataGridLength(1, DataGridLengthUnitType.Star)));
        DialogueGrid.Columns.Add(Text("Tốc độ", nameof(DialogueRow.Speed), 55));
        DialogueGrid.Columns.Add(Text("Nghỉ trước", nameof(DialogueRow.PauseBefore), 80));
        DialogueGrid.Columns.Add(Text("Nghỉ sau", nameof(DialogueRow.PauseAfter), 70));

        BeatGrid.ItemsSource = _beats;
        BeatGrid.Columns.Add(Text("Câu", nameof(BeatRow.Line), 40, readOnly: true));
        BeatGrid.Columns.Add(Text("Lời thoại", nameof(BeatRow.Dialogue), new DataGridLength(1, DataGridLengthUnitType.Star), readOnly: true));
        BeatGrid.Columns.Add(Text("Bắt đầu (ms)", nameof(BeatRow.StartMs), 80));
        BeatGrid.Columns.Add(Combo("Tư thế", nameof(BeatRow.Pose), _poses, 115));
        BeatGrid.Columns.Add(Combo("Biểu cảm", nameof(BeatRow.Expression), _expressions, 105));
        BeatGrid.Columns.Add(Combo("Vị trí", nameof(BeatRow.Position), Positions, 90));
        BeatGrid.Columns.Add(Combo("Hiển thị", nameof(BeatRow.Visible), new[] { "", Shown, Hidden }, 65));
        BeatGrid.Columns.Add(Combo("Vào", nameof(BeatRow.AnimateIn), BeatEntrances, 110));
        BeatGrid.Columns.Add(Combo("Ra", nameof(BeatRow.AnimateOut), Exits, 110));

        ElementGrid.ItemsSource = _elements;
        ElementGrid.Columns.Add(Text("Loại", nameof(ElementRow.Type), 45, readOnly: true));
        ElementGrid.Columns.Add(Text("Nội dung / đường dẫn ảnh", nameof(ElementRow.Content), new DataGridLength(1, DataGridLengthUnitType.Star)));
        ElementGrid.Columns.Add(Text("Câu", nameof(ElementRow.Line), 45));
        ElementGrid.Columns.Add(Text("Từ (ms)", nameof(ElementRow.StartMs), 65));
        ElementGrid.Columns.Add(Text("Đến (ms)", nameof(ElementRow.EndMs), 65));
        ElementGrid.Columns.Add(Text("X", nameof(ElementRow.X), 50));
        ElementGrid.Columns.Add(Text("Y", nameof(ElementRow.Y), 50));
        ElementGrid.Columns.Add(Text("Rộng", nameof(ElementRow.Width), 50));
        ElementGrid.Columns.Add(Text("Cao", nameof(ElementRow.Height), 50));
        ElementGrid.Columns.Add(Combo("Vào", nameof(ElementRow.AnimateIn), ElementEntrances, 110));
        ElementGrid.Columns.Add(Combo("Ra", nameof(ElementRow.AnimateOut), Exits, 110));
    }

    private static string Label<T>(T? value, Dictionary<T, string> labels) where T : struct, Enum =>
        value is { } item ? labels[item] : "";

    private static T? ParseLabel<T>(string label, Dictionary<T, string> labels, string name) where T : struct, Enum
    {
        if (EmptyToNull(label) is not { } text)
        {
            return null;
        }

        foreach (var (value, itemLabel) in labels)
        {
            if (itemLabel == text) return value;
        }

        throw new FormatException($"Chuyển động {name} '{text}' không hợp lệ.");
    }

    private static DataGridTextColumn Text(string header, string property, DataGridLength width, bool readOnly = false) =>
        new() { Header = header, Binding = new Binding(property), Width = width, MinWidth = width.IsStar ? 170 : 20, IsReadOnly = readOnly };

    private static DataGridComboBoxColumn Combo(string header, string property, IEnumerable<string> items, double width) =>
        new() { Header = header, SelectedItemBinding = new Binding(property), ItemsSource = items, Width = width };

    private static string Snake<T>(T value) where T : struct, Enum => JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString());

    private void LoadDocument(string? storyPath)
    {
        _document = null;
        _imports.Clear();
        _sceneIndex = -1;
        ScriptError.Visibility = Visibility.Collapsed;
        if (storyPath is not null)
        {
            try
            {
                _document = ScriptDocument.Load(storyPath);
            }
            catch (Exception ex) when (ex is ScriptException or IOException or UnauthorizedAccessException)
            {
                ScriptError.Text = "Không mở được kịch bản để chỉnh sửa. Sửa story.json rồi chọn Tải lại." + Environment.NewLine + ex.Message;
                ScriptError.Visibility = Visibility.Visible;
            }
        }

        ShowStory();
    }

    private void ShowStory()
    {
        _loading = true;
        try
        {
            var story = _document?.Story;
            TitleBox.Text = story?.Title ?? "";
            TargetDurationBox.Text = story is null ? "" : Number(story.Format.TargetDurationSec);
            LayeredCheck.IsChecked = story?.Presentation is not null;
            BackplateCheck.IsChecked = story?.Presentation?.WhiteBackplate ?? true;
            FpsBox.SelectedItem = story?.Presentation?.Fps ?? 15;

            _speakers.Clear();
            MotionBox.Items.Clear();
            TransitionBox.Items.Clear();
            CharacterBox.Items.Clear();
            if (_document is { } document)
            {
                _speakers.Add(Story.Narrator);
                CharacterBox.Items.Add(NoCharacter);
                foreach (var id in document.Story.Cast)
                {
                    _speakers.Add(id);
                    CharacterBox.Items.Add(id);
                }

                MotionBox.Items.Add("");
                foreach (var motion in document.Library.Brand.MotionPresets.Keys)
                {
                    MotionBox.Items.Add(motion);
                }

                TransitionBox.Items.Add("");
                foreach (var transition in document.Library.Brand.Transitions.Keys)
                {
                    TransitionBox.Items.Add(transition);
                }
            }

            RefreshSceneList(story is null ? -1 : 0);
        }
        finally
        {
            _loading = false;
        }

        LoadScene(SceneList.SelectedIndex);
        _dirty = false;
        ShowVoiceSettings();
        UpdateControls();
    }

    private void RefreshSceneList(int select)
    {
        var wasLoading = _loading;
        _loading = true;
        SceneList.Items.Clear();
        foreach (var scene in _document?.Story.Scenes ?? [])
        {
            SceneList.Items.Add($"{scene.Id} — {Snake(scene.Beat)}");
        }

        SceneList.SelectedIndex = Math.Min(select, SceneList.Items.Count - 1);
        _loading = wasLoading;
    }

    private void LoadScene(int index)
    {
        _loading = true;
        try
        {
            _sceneIndex = index;
            _sceneDirty = false;
            _dialogue.Clear();
            _beats.Clear();
            _elements.Clear();
            if (_document is not { } document || index < 0)
            {
                return;
            }

            var scene = document.Story.Scenes[index];
            SceneIdBox.Text = scene.Id;
            Select(BeatBox, scene.Beat);
            Select(CameraBox, scene.Camera);
            EstimatedBox.Text = Number(scene.EstimatedDurationSec);
            LocationBox.Text = scene.Location;
            ActionBox.Text = scene.Action;
            OnScreenTextBox.Text = scene.OnScreenText ?? "";
            SelectText(MotionBox, scene.Motion);
            SelectText(TransitionBox, scene.TransitionIn);

            BackgroundIdBox.Items.Clear();
            foreach (var (label, id) in new (string, string?)[]
                     {
                         ("Tự xác định từ địa điểm", null), ("Phòng ngủ", "bedroom"), ("Nơi làm việc", "workspace"),
                         ("Phòng khách", "living_room"), ("Nhà bếp", "kitchen"), ("Quán cà phê", "cafe"),
                         ("Đường phố", "street"), ("Màu đơn giản", "plain"),
                     })
            {
                BackgroundIdBox.Items.Add(new Choice<string?>(label, id));
            }

            if (!BackgroundIdBox.Items.Cast<Choice<string?>>().Any(item => item.Value == scene.BackgroundId))
            {
                BackgroundIdBox.Items.Add(new Choice<string?>($"{scene.BackgroundId} (không có trong danh sách)", scene.BackgroundId));
            }

            Select(BackgroundIdBox, scene.BackgroundId);

            var single = scene.Characters.Count <= 1;
            CharacterBox.IsEnabled = ExpressionBox.IsEnabled = PoseBox.IsEnabled = PositionBox.IsEnabled = single;
            CharacterHint.Visibility = single ? Visibility.Collapsed : Visibility.Visible;
            var appearance = scene.Characters.Count == 1 ? scene.Characters[0] : null;
            if (appearance is not null && !CharacterBox.Items.Contains(appearance.CharacterId))
            {
                CharacterBox.Items.Add(appearance.CharacterId);
            }

            CharacterBox.SelectedItem = appearance?.CharacterId ?? NoCharacter;
            LoadCharacterChoices(appearance?.CharacterId, appearance?.Expression, appearance?.Pose);
            PositionBox.SelectedItem = appearance?.Position is { } position ? Snake(position) : "";

            foreach (var line in scene.Dialogue)
            {
                _dialogue.Add(new DialogueRow
                {
                    Speaker = line.Speaker,
                    Text = line.Text,
                    Caption = line.Caption ?? "",
                    Delivery = line.Delivery ?? "",
                    Speed = Number(line.Speed),
                    PauseBefore = Number(line.PauseBeforeSec),
                    PauseAfter = Number(line.PauseAfterSec),
                });
            }

            var presentation = scene.Presentation ?? new ScenePresentation();
            Select(BackgroundModeBox, presentation.Background);
            BackgroundPathBox.Text = presentation.BackgroundPath ?? "";
            foreach (var beat in presentation.Beats ?? [])
            {
                if (beat.Pose is { } pose && !_poses.Contains(pose)) _poses.Add(pose);
                if (beat.Expression is { } expression && !_expressions.Contains(expression)) _expressions.Add(expression);
            }

            RebuildBeats(presentation.Beats ?? []);
            BeatGrid.IsEnabled = single;
            foreach (var element in presentation.Elements ?? [])
            {
                _elements.Add(new ElementRow
                {
                    Type = element.Text is null ? ElementRow.ImageType : ElementRow.TextType,
                    Content = element.Text ?? element.Image ?? "",
                    Line = Number(element.Line),
                    StartMs = Number(element.StartMs),
                    EndMs = Number(element.EndMs),
                    X = Number(element.X),
                    Y = Number(element.Y),
                    Width = Number(element.Width),
                    Height = Number(element.Height),
                    AnimateIn = Label(element.AnimateIn, EntranceLabels),
                    AnimateOut = Label(element.AnimateOut, ExitLabels),
                });
            }
        }
        finally
        {
            _loading = false;
        }
    }

    /// <summary>Expression and pose lists follow the selected character; unknown current values stay selectable.</summary>
    private void LoadCharacterChoices(string? characterId, string? expression, string? pose)
    {
        var character = characterId is null ? null : _document?.Library.FindCharacter(characterId);
        _poses.Clear();
        _expressions.Clear();
        _poses.Add("");
        _expressions.Add("");
        foreach (var item in character?.Poses ?? []) _poses.Add(item.Id);
        foreach (var item in character?.Expressions ?? []) _expressions.Add(item.Id);
        if (expression is not null && !_expressions.Contains(expression)) _expressions.Add(expression);
        if (pose is not null && !_poses.Contains(pose)) _poses.Add(pose);

        ExpressionBox.Items.Clear();
        foreach (var item in _expressions.Where(item => item.Length > 0)) ExpressionBox.Items.Add(item);
        ExpressionBox.SelectedItem = expression ?? (ExpressionBox.Items.Count > 0 ? ExpressionBox.Items[0] : null);
        PoseBox.Items.Clear();
        foreach (var item in _poses) PoseBox.Items.Add(item);
        PoseBox.SelectedItem = pose ?? "";
    }

    /// <summary>One beat row per dialogue line (or a single row 0 for a silent scene), keeping settings by line number.</summary>
    private void RebuildBeats(IReadOnlyList<PresentationBeat> beats)
    {
        _beats.Clear();
        var count = Math.Max(1, _dialogue.Count);
        for (var index = 0; index < count; index++)
        {
            var line = _dialogue.Count == 0 ? 0 : index + 1;
            var beat = beats.FirstOrDefault(item => item.Line == line);
            _beats.Add(new BeatRow
            {
                Line = line,
                Dialogue = _dialogue.Count == 0 ? "(scene không có thoại)" : _dialogue[index].Text,
                StartMs = Number(beat?.StartMs),
                Pose = beat?.Pose ?? "",
                Expression = beat?.Expression ?? "",
                Position = beat?.Position is { } position ? Snake(position) : "",
                Visible = beat?.Visible is null ? "" : beat.Visible.Value ? Shown : Hidden,
                AnimateIn = Label(beat?.AnimateIn, EntranceLabels),
                AnimateOut = Label(beat?.AnimateOut, ExitLabels),
            });
        }
    }

    private List<PresentationBeat> ReadBeats()
    {
        var beats = new List<PresentationBeat>();
        foreach (var row in _beats)
        {
            var start = OptionalInt(row.StartMs, "mốc bắt đầu của nhân vật");
            var pose = EmptyToNull(row.Pose);
            var expression = EmptyToNull(row.Expression);
            var position = EmptyToNull(row.Position) is { } text ? ParseEnum<StagePosition>(text) : (StagePosition?)null;
            var visible = row.Visible switch { Shown => true, Hidden => (bool?)false, _ => null };
            var animateIn = ParseLabel(row.AnimateIn, EntranceLabels, "vào");
            var animateOut = ParseLabel(row.AnimateOut, ExitLabels, "ra");
            if (start is not null || pose is not null || expression is not null || position is not null || visible is not null
                || animateIn is not null || animateOut is not null)
            {
                beats.Add(new PresentationBeat
                {
                    Line = row.Line,
                    StartMs = start,
                    Pose = pose,
                    Expression = expression,
                    Position = position,
                    Visible = visible,
                    AnimateIn = animateIn,
                    AnimateOut = animateOut,
                });
            }
        }

        return beats;
    }

    /// <summary>Copies the scene controls into the document. Returns false (after telling the user) when a value is invalid.</summary>
    private bool CaptureScene()
    {
        if (_document is not { } document || _sceneIndex < 0 || !_sceneDirty)
        {
            return true;
        }

        try
        {
            CommitGrids();
            var scene = document.Story.Scenes[_sceneIndex];
            var dialogue = _dialogue.Select((row, index) => new DialogueLine
            {
                Speaker = row.Speaker.Trim().Length > 0 ? row.Speaker.Trim() : throw new FormatException($"Câu {index + 1} chưa chọn người nói."),
                Text = row.Text.Trim().Length > 0 ? row.Text.Trim() : throw new FormatException($"Câu {index + 1} chưa có lời thoại."),
                Caption = EmptyToNull(row.Caption.Trim()),
                Delivery = EmptyToNull(row.Delivery.Trim()),
                Speed = OptionalDouble(row.Speed, "tốc độ"),
                PauseBeforeSec = OptionalDouble(row.PauseBefore, "khoảng nghỉ trước"),
                PauseAfterSec = OptionalDouble(row.PauseAfter, "khoảng nghỉ sau"),
            }).ToList();

            var characters = scene.Characters;
            if (scene.Characters.Count <= 1)
            {
                characters = CharacterBox.SelectedItem is string id && id != NoCharacter
                    ?
                    [
                        new SceneCharacter
                        {
                            CharacterId = id,
                            Expression = ExpressionBox.SelectedItem as string ?? throw new FormatException("Hãy chọn biểu cảm cho nhân vật."),
                            Pose = EmptyToNull(PoseBox.SelectedItem as string ?? ""),
                            Position = EmptyToNull(PositionBox.SelectedItem as string ?? "") is { } position ? ParseEnum<StagePosition>(position) : null,
                        },
                    ]
                    : [];
            }

            var beats = ReadBeats();
            var elements = _elements.Select((row, index) =>
            {
                var content = row.Content.Trim();
                if (content.Length == 0)
                {
                    throw new FormatException($"Lớp {index + 1} chưa có nội dung hoặc đường dẫn ảnh.");
                }

                return new PresentationElement
                {
                    Text = row.Type == ElementRow.TextType ? content : null,
                    Image = row.Type == ElementRow.ImageType ? content : null,
                    Line = OptionalInt(row.Line, "câu"),
                    StartMs = OptionalInt(row.StartMs, "thời điểm bắt đầu"),
                    EndMs = OptionalInt(row.EndMs, "thời điểm kết thúc"),
                    X = RequiredDouble(row.X, "X"),
                    Y = RequiredDouble(row.Y, "Y"),
                    Width = RequiredDouble(row.Width, "chiều rộng"),
                    Height = RequiredDouble(row.Height, "chiều cao"),
                    AnimateIn = ParseLabel(row.AnimateIn, EntranceLabels, "vào"),
                    AnimateOut = ParseLabel(row.AnimateOut, ExitLabels, "ra"),
                };
            }).ToList();

            var background = ((Choice<PresentationBackground>)BackgroundModeBox.SelectedItem).Value;
            var backgroundPath = EmptyToNull(BackgroundPathBox.Text.Trim());
            var presentation = background == PresentationBackground.Auto && backgroundPath is null && beats.Count == 0 && elements.Count == 0
                ? null
                : new ScenePresentation
                {
                    Background = background,
                    BackgroundPath = backgroundPath,
                    Beats = beats.Count == 0 ? null : beats,
                    Elements = elements.Count == 0 ? null : elements,
                };

            document.ReplaceScene(_sceneIndex, scene with
            {
                Id = SceneIdBox.Text.Trim(),
                Beat = ((Choice<Beat>)BeatBox.SelectedItem).Value,
                Camera = ((Choice<CameraShot>)CameraBox.SelectedItem).Value,
                EstimatedDurationSec = RequiredDouble(EstimatedBox.Text, "thời lượng ước tính"),
                Location = LocationBox.Text.Trim(),
                Action = ActionBox.Text.Trim(),
                OnScreenText = EmptyToNull(OnScreenTextBox.Text.Trim()),
                BackgroundId = (BackgroundIdBox.SelectedItem as Choice<string?>)?.Value,
                Motion = EmptyToNull(MotionBox.SelectedItem as string ?? ""),
                TransitionIn = EmptyToNull(TransitionBox.SelectedItem as string ?? ""),
                Characters = characters,
                Dialogue = dialogue,
                Presentation = presentation,
            });
            _sceneDirty = false;
            return true;
        }
        catch (FormatException ex)
        {
            ShowError(ex.Message);
            return false;
        }
    }

    /// <summary>Scene plus story-level settings and voices.</summary>
    private bool CaptureAll()
    {
        if (_document is not { } document)
        {
            return false;
        }

        if (!CaptureScene())
        {
            return false;
        }

        try
        {
            var story = document.Story;
            var presentation = LayeredCheck.IsChecked == true
                ? new StoryPresentation { Fps = (int)FpsBox.SelectedItem, WhiteBackplate = BackplateCheck.IsChecked == true }
                : null;
            document.Replace(story with
            {
                Title = TitleBox.Text.Trim(),
                Format = story.Format with { TargetDurationSec = RequiredDouble(TargetDurationBox.Text, "thời lượng mục tiêu") },
                Presentation = presentation,
            });
            CaptureVoiceSettings(document);
            return true;
        }
        catch (FormatException ex)
        {
            ShowError(ex.Message);
            return false;
        }
    }

    private bool TrySave()
    {
        if (_document is not { } document || !CaptureAll())
        {
            return false;
        }

        try
        {
            document.Save(_imports);
        }
        catch (Exception ex) when (ex is ScriptException or IOException or UnauthorizedAccessException)
        {
            ShowError(ex.Message);
            return false;
        }

        _imports.Clear();
        _dirty = false;
        StatusText.Text = "Đã lưu kịch bản. Cần dựng lại timeline để video dùng nội dung mới.";
        var index = _sceneIndex;
        RefreshSceneList(index);
        ReloadStoriesSafely();
        RefreshVoiceRows();
        return true;
    }

    /// <summary>True when there is nothing unsaved, or the user saved or agreed to drop the changes.</summary>
    private bool ConfirmDiscard()
    {
        if (!_dirty || _document is null)
        {
            return true;
        }

        var answer = MessageBox.Show(this, "Kịch bản có thay đổi chưa lưu. Lưu lại?", "Filmaker",
            MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
        if (answer == MessageBoxResult.Yes)
        {
            return TrySave();
        }

        if (answer == MessageBoxResult.No)
        {
            _dirty = false;
            return true;
        }

        return false;
    }

    private bool EnsureSaved()
    {
        if (!_dirty || _document is null)
        {
            return true;
        }

        return MessageBox.Show(this, "Kịch bản có thay đổi chưa lưu. Lưu rồi tiếp tục?", "Filmaker",
            MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK && TrySave();
    }

    private void MarkDirty()
    {
        if (_loading || _document is null)
        {
            return;
        }

        if (!_dirty)
        {
            _dirty = true;
            UpdateControls();
        }
    }

    private void MarkSceneDirty()
    {
        if (!_loading && _document is not null)
        {
            _sceneDirty = true;
            MarkDirty();
        }
    }

    private void StoryField_Changed(object sender, RoutedEventArgs e) => MarkDirty();

    private void SceneField_Changed(object sender, RoutedEventArgs e) => MarkSceneDirty();

    private void SceneGrid_CellEditEnding(object? sender, DataGridCellEditEndingEventArgs e)
    {
        if (e.EditAction == DataGridEditAction.Commit)
        {
            MarkSceneDirty();
        }
    }

    private void CharacterBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        _loading = true;
        var id = CharacterBox.SelectedItem as string;
        LoadCharacterChoices(id == NoCharacter ? null : id, null, null);
        _loading = false;
        MarkSceneDirty();
    }

    private void SceneList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || SceneList.SelectedIndex == _sceneIndex)
        {
            return;
        }

        var target = SceneList.SelectedIndex;
        var previous = _sceneIndex;
        if (!CaptureScene())
        {
            _loading = true;
            SceneList.SelectedIndex = previous;
            _loading = false;
            return;
        }

        RefreshSceneList(target);
        LoadScene(target);
    }

    private void AddScene_Click(object sender, RoutedEventArgs e)
    {
        if (_document is not { } document || !CaptureScene())
        {
            return;
        }

        var index = _sceneIndex + 1;
        document.InsertScene(index, document.CreateScene());
        AfterSceneListChange(index);
    }

    private void RemoveScene_Click(object sender, RoutedEventArgs e)
    {
        if (_document is not { } document || _sceneIndex < 0)
        {
            return;
        }

        var scene = document.Story.Scenes[_sceneIndex];
        if (MessageBox.Show(this, $"Xóa scene '{scene.Id}' khỏi kịch bản? File ảnh và giọng của scene không bị xóa.", "Filmaker",
                MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
        {
            return;
        }

        try
        {
            document.RemoveScene(_sceneIndex);
        }
        catch (ScriptException ex)
        {
            ShowError(ex.Message);
            return;
        }

        _sceneDirty = false;
        AfterSceneListChange(Math.Min(_sceneIndex, document.Story.Scenes.Count - 1));
    }

    private void SceneUp_Click(object sender, RoutedEventArgs e) => MoveScene(-1);

    private void SceneDown_Click(object sender, RoutedEventArgs e) => MoveScene(1);

    private void MoveScene(int offset)
    {
        if (_document is not { } document || _sceneIndex < 0 || !CaptureScene())
        {
            return;
        }

        var target = _sceneIndex + offset;
        if (target < 0 || target >= document.Story.Scenes.Count)
        {
            return;
        }

        document.MoveScene(_sceneIndex, target);
        AfterSceneListChange(target);
    }

    private void AfterSceneListChange(int select)
    {
        RefreshSceneList(select);
        LoadScene(select);
        MarkDirty();
    }

    private void AddLine_Click(object sender, RoutedEventArgs e)
    {
        if (_document is null || !CommitDialogue())
        {
            return;
        }

        var speaker = CharacterBox.SelectedItem is string id && id != NoCharacter ? id : Story.Narrator;
        _dialogue.Add(new DialogueRow { Speaker = speaker });
        AfterDialogueChange(_dialogue.Count - 1);
    }

    private void RemoveLine_Click(object sender, RoutedEventArgs e)
    {
        var index = DialogueGrid.SelectedIndex;
        if (index < 0 || !CommitDialogue())
        {
            return;
        }

        _dialogue.RemoveAt(index);
        AfterDialogueChange(Math.Min(index, _dialogue.Count - 1));
    }

    private void LineUp_Click(object sender, RoutedEventArgs e) => MoveLine(-1);

    private void LineDown_Click(object sender, RoutedEventArgs e) => MoveLine(1);

    private void MoveLine(int offset)
    {
        var index = DialogueGrid.SelectedIndex;
        var target = index + offset;
        if (index < 0 || target < 0 || target >= _dialogue.Count || !CommitDialogue())
        {
            return;
        }

        _dialogue.Move(index, target);
        AfterDialogueChange(target);
    }

    private bool CommitDialogue()
    {
        try
        {
            CommitGrids();
            return true;
        }
        catch (FormatException ex)
        {
            ShowError(ex.Message);
            return false;
        }
    }

    private void AfterDialogueChange(int select)
    {
        try
        {
            RebuildBeats(ReadBeats());
        }
        catch (FormatException)
        {
            RebuildBeats([]);
        }

        DialogueGrid.SelectedIndex = select;
        MarkSceneDirty();
    }

    private void CommitGrids()
    {
        foreach (var grid in new[] { DialogueGrid, BeatGrid, ElementGrid })
        {
            if (!grid.CommitEdit(DataGridEditingUnit.Row, exitEditingMode: true))
            {
                throw new FormatException("Không lưu được ô đang chỉnh sửa trong bảng.");
            }
        }

        for (var index = 0; index < _beats.Count && index < _dialogue.Count; index++)
        {
            _beats[index].Dialogue = _dialogue[index].Text;
        }
    }

    private void ChooseBackground_Click(object sender, RoutedEventArgs e)
    {
        if (ChooseMedia(imagesOnly: false) is { } path)
        {
            BackgroundPathBox.Text = path;
            Select(BackgroundModeBox, PresentationBackground.Media);
        }
    }

    private void ClearBackground_Click(object sender, RoutedEventArgs e) => BackgroundPathBox.Text = "";

    private void AddText_Click(object sender, RoutedEventArgs e)
    {
        if (_document is not null)
        {
            _elements.Add(new ElementRow { Type = ElementRow.TextType, Content = "Chữ mới" });
            ElementGrid.SelectedIndex = _elements.Count - 1;
            MarkSceneDirty();
        }
    }

    private void AddImage_Click(object sender, RoutedEventArgs e)
    {
        if (_document is not null && ChooseMedia(imagesOnly: true) is { } path)
        {
            _elements.Add(new ElementRow { Type = ElementRow.ImageType, Content = path, Width = "0.3", Height = "0.2" });
            ElementGrid.SelectedIndex = _elements.Count - 1;
            MarkSceneDirty();
        }
    }

    private void RemoveElement_Click(object sender, RoutedEventArgs e)
    {
        var index = ElementGrid.SelectedIndex;
        if (index >= 0 && ElementGrid.CommitEdit(DataGridEditingUnit.Row, exitEditingMode: true))
        {
            _elements.RemoveAt(index);
            MarkSceneDirty();
        }
    }

    /// <summary>Returns the story-relative path the file will have after saving; the copy happens on save.</summary>
    private string? ChooseMedia(bool imagesOnly)
    {
        if (_document is not { } document)
        {
            return null;
        }

        var dialog = new OpenFileDialog
        {
            Title = imagesOnly ? "Chọn ảnh đạo cụ" : "Chọn ảnh hoặc clip nền",
            Filter = imagesOnly
                ? "Ảnh|*.png;*.jpg;*.jpeg;*.webp"
                : "Ảnh hoặc clip|*.png;*.jpg;*.jpeg;*.webp;*.mp4;*.mov;*.webm;*.mkv",
            InitialDirectory = document.StoryDirectory,
        };
        if (dialog.ShowDialog(this) != true)
        {
            return null;
        }

        var extension = Path.GetExtension(dialog.FileName).ToLowerInvariant();
        if (!AssetConventions.ImageExtensions.Contains(extension)
            && (imagesOnly || !AssetConventions.VideoExtensions.Contains(extension)))
        {
            ShowError("Định dạng file không được hỗ trợ.");
            return null;
        }

        var stem = Path.GetFileNameWithoutExtension(AssetConventions.SafeFileName(dialog.FileName, "media"));
        if (stem.Length > 40)
        {
            stem = stem[..40];
        }

        var relative = $"{AssetConventions.LayeredMediaFolder}/{stem}-{Guid.NewGuid():N}{extension}";
        _imports.Add(relative, dialog.FileName);
        return relative;
    }

    private void Save_Click(object sender, RoutedEventArgs e) => TrySave();

    private void Revert_Click(object sender, RoutedEventArgs e)
    {
        if (_dirty && MessageBox.Show(this, "Bỏ mọi thay đổi chưa lưu và tải lại kịch bản từ file?", "Filmaker",
                MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
        {
            return;
        }

        LoadDocument(_storyPath);
    }

    private static void Select<T>(ComboBox box, T value) =>
        box.SelectedItem = box.Items.Cast<Choice<T>>().FirstOrDefault(item => EqualityComparer<T>.Default.Equals(item.Value, value));

    private static void SelectText(ComboBox box, string? value)
    {
        value ??= "";
        if (!box.Items.Contains(value))
        {
            box.Items.Add(value);
        }

        box.SelectedItem = value;
    }

    private static string? EmptyToNull(string value) => value.Length == 0 ? null : value;

    private static string Number(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "";

    private static string Number(double? value) => value?.ToString("R", CultureInfo.InvariantCulture) ?? "";

    private static T ParseEnum<T>(string snake) where T : struct, Enum =>
        Enum.GetValues<T>().Cast<T?>().FirstOrDefault(value => Snake(value!.Value) == snake)
        ?? throw new FormatException($"Giá trị không hợp lệ: '{snake}'.");

    private static int? OptionalInt(string text, string description)
    {
        text = text.Trim();
        if (text.Length == 0)
        {
            return null;
        }

        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? value
            : throw new FormatException($"'{text}' không phải số nguyên không âm hợp lệ cho {description}.");
    }

    private static double? OptionalDouble(string text, string description) =>
        text.Trim().Length == 0 ? null : RequiredDouble(text, description);

    private static double RequiredDouble(string text, string description)
    {
        text = text.Trim().Replace(',', '.');
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value)
            ? value
            : throw new FormatException($"'{text}' không phải số hợp lệ cho {description}.");
    }
}
