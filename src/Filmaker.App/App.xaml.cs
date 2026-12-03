using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Filmaker.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += ShowUnhandled;

        string studio;
        try
        {
            studio = StudioPath.Resolve(e.Args);
        }
        catch (Exception ex) when (ex is ArgumentException or DirectoryNotFoundException)
        {
            MessageBox.Show(ex.Message + Environment.NewLine + Environment.NewLine + "Hãy chọn thư mục studio chứa brand\\brand.json.",
                "Filmaker", MessageBoxButton.OK, MessageBoxImage.Information);
            var dialog = new OpenFolderDialog { Title = "Chọn thư mục studio chứa brand\\brand.json" };
            if (dialog.ShowDialog() != true || !StudioPath.IsStudio(dialog.FolderName))
            {
                if (dialog.FolderName.Length > 0)
                {
                    MessageBox.Show("Thư mục đã chọn không có brand\\brand.json.", "Filmaker", MessageBoxButton.OK, MessageBoxImage.Error);
                }

                Shutdown(2);
                return;
            }

            studio = dialog.FolderName;
        }

        MainWindow = new MainWindow(studio);
        MainWindow.Show();
    }

    private static void ShowUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(e.Exception.Message, "Filmaker — lỗi", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
