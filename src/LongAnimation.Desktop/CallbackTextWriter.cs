using System.Text;

namespace LongAnimation.Desktop;

internal sealed class CallbackTextWriter(Action<string> write) : TextWriter
{
    public override Encoding Encoding => Encoding.UTF8;
    public override void Write(char value) => write(value.ToString());
    public override void Write(string? value)
    {
        if (value is not null) write(value);
    }

    public override void WriteLine() => write(NewLine);
    public override void WriteLine(string? value) => write(value + NewLine);
}
