using System.IO;
using System.Windows;
using System.Windows.Threading;
using Gorillas.Core;

namespace Gorillas;

public partial class App : Application
{
    public App()
    {
        InitializeComponent();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        try
        {
            string dataDirectory = DataDirectory(e.Args);
            Directory.CreateDirectory(dataDirectory);

            var screen = new QbScreen(PixelFont.Create());
            var view = new ScreenView(screen);
            var host = new WindowGameHost();
            view.KeyPressed += host.PushKey;
            host.Stepped += view.Present;

            var window = new MainWindow(view);
            MainWindow = window;
            window.Closed += (_, _) => host.Dispose(); // lets the game out of whatever it is waiting for
            window.Show();
            PlayAsync(screen, host, dataDirectory);
        }
        catch (Exception exception)
        {
            Report(exception);
            Shutdown();
        }
    }

    private async void PlayAsync(QbScreen screen, WindowGameHost host, string dataDirectory)
    {
        try
        {
            await new GorillasGame(screen, host, dataDirectory).RunAsync();
        }
        catch (OperationCanceledException)
        {
            // The window was closed.
        }
        catch (Exception exception)
        {
            Report(exception);
        }

        if (!Dispatcher.HasShutdownStarted)
            Shutdown();
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Report(e.Exception);
        e.Handled = true;
        if (!Dispatcher.HasShutdownStarted)
            Shutdown();
    }

    /// <summary>Where Gorillas.ini and Gorillas.lge live: %LocalAppData%\Gorillas, or the folder given as --data.</summary>
    private static string DataDirectory(string[] args)
    {
        for (int i = 0; i + 1 < args.Length; i++)
            if (args[i] == "--data")
                return Path.GetFullPath(args[i + 1]);
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Gorillas");
    }

    private static void Report(Exception exception)
    {
        string message = exception.Message;
        if (exception is not GameExitException)
            message = "The game ran into a problem and has to close.\n\n" + exception;
        MessageBox.Show(message, "Gorillas", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
