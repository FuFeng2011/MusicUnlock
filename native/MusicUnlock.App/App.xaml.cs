using System.Windows;

namespace MusicUnlock.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Theme.ApplyInitial();
        var window = new MainWindow(e.Args);
        MainWindow = window;
        window.Show();
    }
}
