namespace LongAnimation.Desktop;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        try
        {
            Application.Run(new MainForm(StudioPath.Resolve(args)));
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Long Animation Studio", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
