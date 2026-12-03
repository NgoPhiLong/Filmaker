namespace Filmaker.App;

internal sealed record Choice<T>(string Label, T Value)
{
    public override string ToString() => Label;
}

/// <summary>Grid rows hold raw text; it is parsed and validated when the scene is captured.</summary>
internal sealed class DialogueRow
{
    public string Speaker { get; set; } = "";
    public string Text { get; set; } = "";
    public string Caption { get; set; } = "";
    public string Delivery { get; set; } = "";
    public string Speed { get; set; } = "";
    public string PauseBefore { get; set; } = "";
    public string PauseAfter { get; set; } = "";
}

internal sealed class BeatRow
{
    public int Line { get; set; }
    public string Dialogue { get; set; } = "";
    public string StartMs { get; set; } = "";
    public string Pose { get; set; } = "";
    public string Expression { get; set; } = "";
    public string Position { get; set; } = "";
    public string Visible { get; set; } = "";
    public string AnimateIn { get; set; } = "";
    public string AnimateOut { get; set; } = "";
}

internal sealed class ElementRow
{
    public const string TextType = "Chữ";
    public const string ImageType = "Ảnh";

    public string Type { get; set; } = TextType;
    public string Content { get; set; } = "";
    public string Line { get; set; } = "";
    public string StartMs { get; set; } = "";
    public string EndMs { get; set; } = "";
    public string X { get; set; } = "0.1";
    public string Y { get; set; } = "0.1";
    public string Width { get; set; } = "0.8";
    public string Height { get; set; } = "0.2";
    public string AnimateIn { get; set; } = "";
    public string AnimateOut { get; set; } = "";
}

internal sealed class SpeakerVoiceRow
{
    public string Speaker { get; set; } = "";
    public string Voice { get; set; } = "";
}

internal sealed record VoiceRow(string Key, string Speaker, string Text, string Voice, string Rate, string Status);
