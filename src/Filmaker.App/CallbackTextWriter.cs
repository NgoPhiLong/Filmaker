using System.IO;
using System.Text;

namespace Filmaker.App;

/// <summary>Forwards everything the pipeline writes to the log panel.</summary>
internal sealed class CallbackTextWriter(Action<string> write) : TextWriter
{
    public override Encoding Encoding => Encoding.UTF8;

    public override void Write(char value) => write(value.ToString());

    public override void Write(string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            write(value);
        }
    }

    public override void WriteLine(string? value) => write(value + Environment.NewLine);
}
