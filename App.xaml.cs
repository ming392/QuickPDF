using System.IO;
using System.Windows;

namespace QuickPDF;

public partial class App : Application
{
    private OpenRequestChannel? channel;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        string[] paths = e.Args.Select(ResolvePath).ToArray();
        bool listen = false;
        try
        {
            channel = new OpenRequestChannel();
            listen = channel.TakeOwnership();
            if (!listen && channel.Forward(paths).GetAwaiter().GetResult())
            {
                Shutdown();
                return;
            }
            listen |= channel.TakeOwnership();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceError(ex.ToString());
        }

        var window = new ReaderWindow();
        MainWindow = window;
        window.Show();
        if (listen)
        {
            _ = channel!.Listen(request =>
            {
                if (Dispatcher.HasShutdownStarted)
                    return;
                _ = Dispatcher.InvokeAsync(() =>
                {
                    if (window.WindowState == WindowState.Minimized)
                        window.WindowState = WindowState.Normal;
                    window.Activate();
                    _ = window.OpenFiles(request);
                });
            });
        }
        if (paths.Length > 0)
            _ = window.OpenFiles(paths);
    }

    private static string ResolvePath(string path)
    {
        try { return Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        channel?.Dispose();
        base.OnExit(e);
    }
}
