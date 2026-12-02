using System.Globalization;
using LongAnimation.Core.Json;
using LongAnimation.Core.Models;
using LongAnimation.Core.Studio;
using LongAnimation.Core.Validation;

namespace LongAnimation.Desktop;

internal sealed class LayeredEditor : Form
{
    private readonly string _storyPath;
    private readonly string _storyDirectory;
    private readonly StudioLibrary _library;
    private readonly Dictionary<string, string> _imports = new(StringComparer.Ordinal);
    private string _original;
    private Story _story;
    private int _currentScene = -1;
    private bool _loading;
    private bool _dirty;
    private bool _saved;

    private readonly CheckBox _enabled = new() { Text = "Bật chế độ nhiều lớp", AutoSize = true };
    private readonly CheckBox _backplate = new() { Text = "Khung trắng sau Long", AutoSize = true };
    private readonly ComboBox _fps = ListBox("Fps");
    private readonly ComboBox _scenes = ListBox("Scene");
    private readonly ComboBox _background = ListBox("Background");
    private readonly ComboBox _backgroundId = ListBox("BackgroundId");
    private readonly TextBox _backgroundPath = new() { Name = "BackgroundPath", ReadOnly = true, Dock = DockStyle.Fill };
    private readonly TextBox _screenText = new() { Name = "ScreenText", Dock = DockStyle.Fill };
    private readonly DataGridView _beats = Grid("Beats");
    private readonly DataGridView _elements = Grid("Elements");

    public LayeredEditor(string storyPath, string studioRoot)
    {
        _storyPath = Path.GetFullPath(storyPath);
        _storyDirectory = Path.GetDirectoryName(_storyPath)!;
        _original = File.ReadAllText(_storyPath);
        var report = new ValidationReport();
        _library = StudioLibrary.Load(studioRoot, report, checkFiles: false)
            ?? throw new InvalidOperationException(Describe(report));
        _story = DocumentLoader.Parse<Story>(_original, DocumentKind.Story, report.For(_storyPath))
            ?? throw new InvalidOperationException(Describe(report));
        StoryRules.Check(_story, _library, report.For(_storyPath));
        if (report.HasErrors) throw new InvalidOperationException(Describe(report));

        Name = "LayeredEditor";
        Text = "Chỉnh timeline nhiều lớp";
        StartPosition = FormStartPosition.CenterParent;
        Width = 1250;
        Height = 880;
        MinimumSize = new Size(950, 680);
        AutoScaleMode = AutoScaleMode.Dpi;

        _loading = true;
        _fps.Items.AddRange([12, 15, 24, 25, 30, 50, 60]);
        _fps.SelectedItem = _story.Presentation?.Fps ?? 15;
        _enabled.Checked = _story.Presentation is not null;
        _backplate.Checked = _story.Presentation?.WhiteBackplate ?? true;
        _background.Items.AddRange(
        [
            new Choice<PresentationBackground>("Tự chọn", PresentationBackground.Auto),
            new Choice<PresentationBackground>("Màu đơn giản", PresentationBackground.Plain),
            new Choice<PresentationBackground>("Bối cảnh studio", PresentationBackground.Design),
            new Choice<PresentationBackground>("Ảnh hoặc clip", PresentationBackground.Media),
        ]);
        _backgroundId.Items.AddRange(
        [
            new Choice<string?>("Tự xác định từ location", null),
            new Choice<string?>("Phòng ngủ", "bedroom"),
            new Choice<string?>("Nơi làm việc", "workspace"),
            new Choice<string?>("Phòng khách", "living_room"),
            new Choice<string?>("Nhà bếp", "kitchen"),
            new Choice<string?>("Quán cà phê", "cafe"),
            new Choice<string?>("Đường phố", "street"),
            new Choice<string?>("Màu đơn giản", "plain"),
        ]);
        foreach (var scene in _story.Scenes) _scenes.Items.Add($"{scene.Id} — {scene.Beat}");
        ConfigureBeats();
        ConfigureElements();

        var browseBackground = Button("Chọn ảnh/clip…", "BrowseBackground");
        browseBackground.Click += (_, _) => ChooseBackground();
        var clearBackground = Button("Bỏ file", "ClearBackground");
        clearBackground.Click += (_, _) => _backgroundPath.Text = "";
        var addText = Button("Thêm chữ", "AddText");
        addText.Click += (_, _) => AddElement("Chữ");
        var addImage = Button("Thêm ảnh", "AddImage");
        addImage.Click += (_, _) => AddElement("Ảnh");
        var remove = Button("Xóa lớp đang chọn", "RemoveElement");
        remove.Click += (_, _) =>
        {
            if (_elements.CurrentRow is { } row) _elements.Rows.Remove(row);
        };
        var save = Button("Lưu và đóng", "Save");
        save.Click += (_, _) => Save();
        var cancel = Button("Hủy", "Cancel");
        cancel.Click += (_, _) => Close();

        var settings = Flow(_enabled, _backplate, new Label { Text = "FPS:", AutoSize = true }, _fps);
        var background = Flow(
            new Label { Text = "Nền:", AutoSize = true }, _background,
            new Label { Text = "Bối cảnh:", AutoSize = true }, _backgroundId,
            browseBackground, clearBackground);
        var scenePanel = Stack(
            Flow(new Label { Text = "Scene:", AutoSize = true }, _scenes),
            background, Field("File nền tương đối với story", _backgroundPath),
            Field("Tiêu đề / chữ màn kết thúc của scene", _screenText));
        var beatPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 4, 0, 4) };
        beatPanel.Controls.Add(_beats);
        var elementPanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        elementPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        elementPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        elementPanel.Controls.Add(Flow(addText, addImage, remove), 0, 0);
        elementPanel.Controls.Add(_elements, 0, 1);
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1, RowCount = 9 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 52));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 48));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(settings, 0, 0);
        root.Controls.Add(Hint("Mốc tính bằng mili giây từ đầu scene. Để trống để tự căn theo câu; chưa có file thoại thì dùng ước tính. Không có khẩu hình."), 0, 1);
        root.Controls.Add(scenePanel, 0, 2);
        root.Controls.Add(Hint("Nhân vật theo câu: để trống để kế thừa scene. Cảnh cận mặt ưu tiên biểu cảm; ảnh toàn thân có sẵn biểu cảm riêng."), 0, 3);
        root.Controls.Add(beatPanel, 0, 4);
        root.Controls.Add(Hint("Chữ/đạo cụ: X, Y, rộng, cao theo tỉ lệ 0–1 của khung 9:16. Khung trắng che phần trong suốt của sprite; không sửa alpha gốc."), 0, 5);
        root.Controls.Add(elementPanel, 0, 6);
        root.Controls.Add(Hint("Chỉ dùng media được phép. Tránh chọn nền đã có Long nếu không muốn nhân vật xuất hiện hai lần."), 0, 7);
        root.Controls.Add(Flow(save, cancel), 0, 8);
        Controls.Add(root);

        _enabled.CheckedChanged += Changed;
        _backplate.CheckedChanged += Changed;
        _fps.SelectedIndexChanged += Changed;
        _background.SelectedIndexChanged += Changed;
        _backgroundId.SelectedIndexChanged += Changed;
        _backgroundPath.TextChanged += Changed;
        _screenText.TextChanged += Changed;
        _beats.CellValueChanged += Changed;
        _beats.CellBeginEdit += Changed;
        _elements.CellValueChanged += Changed;
        _elements.CellBeginEdit += Changed;
        _elements.RowsAdded += Changed;
        _elements.RowsRemoved += Changed;
        _scenes.SelectedIndexChanged += SceneChanged;
        FormClosing += ConfirmClose;
        _scenes.SelectedIndex = _story.Scenes.Count > 0 ? 0 : -1;
        if (_scenes.SelectedIndex >= 0) LoadScene(_scenes.SelectedIndex);
        _loading = false;
    }

    private void ConfigureBeats()
    {
        _beats.Columns.Add(TextColumn("Line", "Câu", 45, true));
        _beats.Columns.Add(TextColumn("Dialogue", "Lời thoại", 230, true));
        _beats.Columns.Add(TextColumn("Start", "Bắt đầu ms", 90));
        _beats.Columns.Add(ComboColumn("Pose", "Tư thế", 130));
        _beats.Columns.Add(ComboColumn("Expression", "Biểu cảm", 130));
        var position = ComboColumn("Position", "Vị trí", 100);
        position.Items.AddRange("", "left", "center", "right", "foreground", "background");
        _beats.Columns.Add(position);
        var visible = ComboColumn("Visible", "Hiển thị", 100);
        visible.Items.AddRange("", "Hiện", "Ẩn");
        _beats.Columns.Add(visible);
    }

    private void ConfigureElements()
    {
        var type = ComboColumn("Type", "Loại", 65);
        type.Items.AddRange("Chữ", "Ảnh");
        _elements.Columns.Add(type);
        _elements.Columns.Add(TextColumn("Content", "Nội dung / đường dẫn ảnh", 230));
        _elements.Columns.Add(new DataGridViewButtonColumn { Name = "Browse", HeaderText = "Chọn ảnh", Text = "Chọn…", UseColumnTextForButtonValue = true, Width = 75 });
        _elements.Columns.Add(TextColumn("Line", "Câu", 45));
        _elements.Columns.Add(TextColumn("Start", "Từ ms", 70));
        _elements.Columns.Add(TextColumn("End", "Đến ms", 70));
        _elements.Columns.Add(TextColumn("X", "X", 55));
        _elements.Columns.Add(TextColumn("Y", "Y", 55));
        _elements.Columns.Add(TextColumn("Width", "Rộng", 55));
        _elements.Columns.Add(TextColumn("Height", "Cao", 55));
        _elements.CellContentClick += (_, e) =>
        {
            if (e.RowIndex < 0 || _elements.Columns[e.ColumnIndex].Name != "Browse") return;
            var row = _elements.Rows[e.RowIndex];
            if (Cell(row, "Type") != "Ảnh")
            {
                MessageBox.Show(this, "Nút này chỉ dùng cho lớp ảnh.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var path = ChooseMedia(imagesOnly: true);
            if (path is not null) row.Cells["Content"].Value = path;
        };
    }

    private void SceneChanged(object? sender, EventArgs e)
    {
        if (_loading || _scenes.SelectedIndex == _currentScene) return;
        if (!TryCaptureScene())
        {
            _loading = true;
            _scenes.SelectedIndex = _currentScene;
            _loading = false;
            return;
        }

        LoadScene(_scenes.SelectedIndex);
    }

    private void LoadScene(int index)
    {
        if (index < 0) return;
        _loading = true;
        _currentScene = index;
        var scene = _story.Scenes[index];
        var presentation = scene.Presentation ?? new ScenePresentation();
        Select(_background, presentation.Background);
        if (!_backgroundId.Items.Cast<Choice<string?>>().Any(item => item.Value == scene.BackgroundId))
            _backgroundId.Items.Add(new Choice<string?>($"{scene.BackgroundId} (không có trong danh sách)", scene.BackgroundId));
        Select(_backgroundId, scene.BackgroundId);
        _backgroundPath.Text = presentation.BackgroundPath ?? "";
        _screenText.Text = scene.OnScreenText ?? "";
        _beats.Rows.Clear();
        var character = scene.Characters.Count == 1 ? _library.FindCharacter(scene.Characters[0].CharacterId) : null;
        var poses = (DataGridViewComboBoxColumn)_beats.Columns["Pose"]!;
        var expressions = (DataGridViewComboBoxColumn)_beats.Columns["Expression"]!;
        poses.Items.Clear();
        expressions.Items.Clear();
        poses.Items.Add("");
        expressions.Items.Add("");
        foreach (var pose in character?.Poses ?? []) poses.Items.Add(pose.Id);
        foreach (var expression in character?.Expressions ?? []) expressions.Items.Add(expression.Id);
        foreach (var beat in presentation.Beats ?? [])
        {
            if (beat.Pose is { } pose && !poses.Items.Contains(pose)) poses.Items.Add(pose);
            if (beat.Expression is { } expression && !expressions.Items.Contains(expression)) expressions.Items.Add(expression);
        }

        var count = Math.Max(1, scene.Dialogue.Count);
        for (var indexInScene = 0; indexInScene < count; indexInScene++)
        {
            var line = scene.Dialogue.Count == 0 ? 0 : indexInScene + 1;
            var beat = presentation.Beats?.FirstOrDefault(item => item.Line == line);
            var dialogue = scene.Dialogue.Count == 0 ? "(scene không có thoại)" : scene.Dialogue[indexInScene].Text;
            _beats.Rows.Add(line, dialogue, Number(beat?.StartMs), beat?.Pose ?? "", beat?.Expression ?? "",
                beat?.Position?.ToString().ToLowerInvariant() ?? "", beat?.Visible is null ? "" : beat.Visible.Value ? "Hiện" : "Ẩn");
        }

        _beats.Enabled = scene.Characters.Count == 1;
        _elements.Rows.Clear();
        foreach (var element in presentation.Elements ?? [])
        {
            _elements.Rows.Add(element.Text is null ? "Ảnh" : "Chữ", element.Text ?? element.Image ?? "", "",
                Number(element.Line), Number(element.StartMs), Number(element.EndMs),
                Number(element.X), Number(element.Y), Number(element.Width), Number(element.Height));
        }

        _loading = false;
    }

    private bool TryCaptureScene()
    {
        if (_currentScene < 0) return true;
        try
        {
            if (!_beats.EndEdit() || !_elements.EndEdit())
                throw new InvalidOperationException("Không lưu được ô đang chỉnh sửa.");
            var scene = _story.Scenes[_currentScene];
            var beats = new List<PresentationBeat>();
            foreach (DataGridViewRow row in _beats.Rows)
            {
                var line = Convert.ToInt32(row.Cells["Line"].Value, CultureInfo.InvariantCulture);
                var start = OptionalInt(row, "Start", "mốc nhân vật");
                var pose = EmptyToNull(Cell(row, "Pose"));
                var expression = EmptyToNull(Cell(row, "Expression"));
                var positionText = EmptyToNull(Cell(row, "Position"));
                var position = positionText is null ? (StagePosition?)null : Enum.Parse<StagePosition>(positionText, ignoreCase: true);
                var visible = Cell(row, "Visible") switch { "Hiện" => true, "Ẩn" => (bool?)false, _ => null };
                if (start is not null || pose is not null || expression is not null || position is not null || visible is not null)
                    beats.Add(new PresentationBeat { Line = line, StartMs = start, Pose = pose, Expression = expression, Position = position, Visible = visible });
            }

            var elements = new List<PresentationElement>();
            foreach (DataGridViewRow row in _elements.Rows)
            {
                var content = Cell(row, "Content").Trim();
                var type = Cell(row, "Type");
                if (type is not ("Chữ" or "Ảnh") || content.Length == 0)
                    throw new InvalidOperationException("Mỗi lớp bổ sung cần chọn loại và nhập nội dung hoặc đường dẫn ảnh.");
                elements.Add(new PresentationElement
                {
                    Text = type == "Chữ" ? content : null,
                    Image = type == "Ảnh" ? content : null,
                    Line = OptionalInt(row, "Line", "câu"),
                    StartMs = OptionalInt(row, "Start", "thời điểm bắt đầu"),
                    EndMs = OptionalInt(row, "End", "thời điểm kết thúc"),
                    X = RequiredDouble(row, "X"), Y = RequiredDouble(row, "Y"),
                    Width = RequiredDouble(row, "Width"), Height = RequiredDouble(row, "Height"),
                });
            }

            var selectedBackground = ((Choice<PresentationBackground>)_background.SelectedItem!).Value;
            var scenePresentation = new ScenePresentation
            {
                Background = selectedBackground,
                BackgroundPath = EmptyToNull(_backgroundPath.Text.Trim()),
                Beats = beats,
                Elements = elements,
            };
            var updated = scene with
            {
                BackgroundId = ((Choice<string?>)_backgroundId.SelectedItem!).Value,
                OnScreenText = EmptyToNull(_screenText.Text.Trim()),
                Presentation = scenePresentation,
            };
            _story = _story with { Scenes = _story.Scenes.Select((item, index) => index == _currentScene ? updated : item).ToList() };
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException or ArgumentException)
        {
            MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    private void Save()
    {
        if (!TryCaptureScene()) return;
        try
        {
            var candidate = _story with
            {
                Presentation = _enabled.Checked
                    ? new StoryPresentation { Fps = (int)_fps.SelectedItem!, WhiteBackplate = _backplate.Checked }
                    : null,
            };
            var serialized = StudioJson.Serialize(candidate);
            var report = new ValidationReport();
            var parsed = DocumentLoader.Parse<Story>(serialized, DocumentKind.Story, report.For(_storyPath));
            if (parsed is not null) StoryRules.Check(parsed, _library, report.For(_storyPath));
            if (report.HasErrors) throw new InvalidOperationException(Describe(report));
            if (!string.Equals(File.ReadAllText(_storyPath), _original, StringComparison.Ordinal))
                throw new InvalidOperationException("story.json đã thay đổi bên ngoài. Không ghi đè; hãy hủy và mở lại editor.");

            var referenced = candidate.Scenes.SelectMany(scene =>
                (scene.Presentation?.Elements ?? []).Select(element => element.Image)
                .Append(scene.Presentation?.BackgroundPath)).OfType<string>().ToHashSet(StringComparer.Ordinal);
            var copied = new List<string>();
            var temp = _storyPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                foreach (var (relative, source) in _imports.Where(item => referenced.Contains(item.Key)))
                {
                    var destination = AssetConventions.ToFullPath(_storyDirectory, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    File.Copy(source, destination, overwrite: false);
                    copied.Add(destination);
                }

                StudioJson.WriteText(temp, serialized);
                if (!string.Equals(File.ReadAllText(_storyPath), _original, StringComparison.Ordinal))
                    throw new InvalidOperationException("story.json đã thay đổi bên ngoài. Không ghi đè; hãy hủy và mở lại editor.");
                File.Move(temp, _storyPath, overwrite: true);
                _saved = true;
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
                if (!_saved)
                    foreach (var path in copied) File.Delete(path);
            }

            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ChooseBackground()
    {
        var path = ChooseMedia(imagesOnly: false);
        if (path is null) return;
        _backgroundPath.Text = path;
        Select(_background, PresentationBackground.Media);
    }

    private string? ChooseMedia(bool imagesOnly)
    {
        using var dialog = new OpenFileDialog
        {
            Title = imagesOnly ? "Chọn ảnh đạo cụ" : "Chọn ảnh hoặc clip nền",
            Filter = imagesOnly
                ? "Ảnh|*.png;*.jpg;*.jpeg;*.webp"
                : "Ảnh hoặc clip|*.png;*.jpg;*.jpeg;*.webp;*.mp4;*.mov;*.webm;*.mkv",
            InitialDirectory = _storyDirectory,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return null;
        var extension = Path.GetExtension(dialog.FileName).ToLowerInvariant();
        if (!AssetConventions.ImageExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase)
            && (imagesOnly || !AssetConventions.VideoExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase)))
        {
            MessageBox.Show(this, "Định dạng file không được hỗ trợ.", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return null;
        }

        var safe = AssetConventions.SafeFileName(dialog.FileName, "media");
        var stem = Path.GetFileNameWithoutExtension(safe);
        if (stem.Length > 40) stem = stem[..40];
        var relative = $"{AssetConventions.LayeredMediaFolder}/{stem}-{Guid.NewGuid():N}{extension}";
        _imports.Add(relative, dialog.FileName);
        return relative;
    }

    private void AddElement(string type)
    {
        _elements.Rows.Add(type, "", "", "", "", "", "0.1", "0.1", "0.8", "0.2");
        _dirty = true;
    }

    private void ConfirmClose(object? sender, FormClosingEventArgs e)
    {
        if (!_saved && _dirty && MessageBox.Show(this, "Bỏ các thay đổi chưa lưu?", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            e.Cancel = true;
    }

    private void Changed(object? sender, EventArgs e)
    {
        if (!_loading) _dirty = true;
    }

    private static string Describe(ValidationReport report) =>
        string.Join(Environment.NewLine, report.Issues.Where(issue => issue.Severity == Severity.Error).Select(issue => issue.ToString()));

    private static string Cell(DataGridViewRow row, string column) => Convert.ToString(row.Cells[column].Value, CultureInfo.InvariantCulture) ?? "";
    private static string? EmptyToNull(string value) => value.Length == 0 ? null : value;
    private static string Number(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "";
    private static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static int? OptionalInt(DataGridViewRow row, string column, string description)
    {
        var text = Cell(row, column).Trim();
        if (text.Length == 0) return null;
        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
            throw new InvalidOperationException($"'{text}' không phải số nguyên không âm hợp lệ cho {description}.");
        return value;
    }

    private static double RequiredDouble(DataGridViewRow row, string column)
    {
        var text = Cell(row, column).Trim();
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value))
            throw new InvalidOperationException($"'{text}' không phải số hợp lệ cho {column}. Dùng dấu chấm thập phân.");
        return value;
    }

    private static void Select<T>(ComboBox box, T value) =>
        box.SelectedItem = box.Items.Cast<Choice<T>>().First(item => EqualityComparer<T>.Default.Equals(item.Value, value));

    private static ComboBox ListBox(string name) =>
        new() { Name = name, DropDownStyle = ComboBoxStyle.DropDownList, Width = 160 };

    private static DataGridView Grid(string name)
    {
        var grid = new DataGridView
        {
            Name = name, Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
            AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells, RowHeadersVisible = false,
            MultiSelect = false, SelectionMode = DataGridViewSelectionMode.CellSelect,
        };
        grid.DataError += (_, e) =>
        {
            e.ThrowException = false;
            MessageBox.Show("Giá trị trong bảng không hợp lệ.", "Timeline nhiều lớp", MessageBoxButtons.OK, MessageBoxIcon.Error);
        };
        return grid;
    }

    private static DataGridViewTextBoxColumn TextColumn(string name, string label, int width, bool readOnly = false) =>
        new() { Name = name, HeaderText = label, Width = width, ReadOnly = readOnly };
    private static DataGridViewComboBoxColumn ComboColumn(string name, string label, int width) =>
        new() { Name = name, HeaderText = label, Width = width, DisplayStyle = DataGridViewComboBoxDisplayStyle.DropDownButton };
    private static Button Button(string text, string name) => new() { Text = text, Name = name, AutoSize = true, Padding = new Padding(8, 3, 8, 3) };
    private static Label Hint(string text) => new() { Text = text, AutoSize = true, ForeColor = Color.DimGray, MaximumSize = new Size(1100, 0) };
    private static FlowLayoutPanel Flow(params Control[] controls)
    {
        var panel = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top, WrapContents = true };
        panel.Controls.AddRange(controls);
        return panel;
    }

    private static TableLayoutPanel Stack(params Control[] controls)
    {
        var panel = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Top, ColumnCount = 1, RowCount = controls.Length };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (var row = 0; row < controls.Length; row++)
        {
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            panel.Controls.Add(controls[row], 0, row);
        }

        return panel;
    }

    private static TableLayoutPanel Field(string title, Control control)
    {
        var panel = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Top, ColumnCount = 1, RowCount = 2 };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.Controls.Add(new Label { Text = title, AutoSize = true }, 0, 0);
        panel.Controls.Add(control, 0, 1);
        return panel;
    }

    private sealed record Choice<T>(string Label, T Value)
    {
        public override string ToString() => Label;
    }
}
