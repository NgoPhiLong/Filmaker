namespace LongAnimation.Desktop;

internal sealed class TextDialog : Form
{
    public TextDialog(string title, string content)
    {
        Text = title;
        StartPosition = FormStartPosition.CenterParent;
        Width = 900;
        Height = 700;
        MinimumSize = new Size(600, 450);
        var text = new RichTextBox { Name = "GuideContent", Dock = DockStyle.Fill, ReadOnly = true, Text = content, Font = new Font("Segoe UI", 11), BackColor = SystemColors.Window };
        var close = new Button { Text = "Đóng", AutoSize = true, DialogResult = DialogResult.Cancel };
        var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8) };
        footer.Controls.Add(close);
        Controls.Add(text);
        Controls.Add(footer);
        AcceptButton = CancelButton = close;
    }
}
