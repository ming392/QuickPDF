using System.Windows;

namespace QuickPDF;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var window = new ReaderWindow();
        MainWindow = window;
        window.Show();
        if (e.Args.Length > 0)
            _ = window.OpenPdf(e.Args[0]);
    }
}
