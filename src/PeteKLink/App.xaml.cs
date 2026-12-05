using System.Windows;
using System.Windows.Threading;
using PeteKLink.Services;
using PeteKLink.ViewModels;

namespace PeteKLink;

public partial class App : Application
{
    StartupOptions _options = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _options = StartupOptions.Parse(e.Args);
        if (e.Args.Length == 2 && e.Args[0] == "--export-icon")
        {
            // Writes the app icon (.ico) and quits: used to make src/PeteKLink/PeteKLink.ico.
            Controls.AppIcon.SaveIco(e.Args[1]);
            Shutdown();
            return;
        }
        DispatcherUnhandledException += OnUnhandledException;

        var settings = SettingsStore.Load();
        var vm = new MainViewModel(settings, persist: !_options.IsSnapshot);
        var window = new MainWindow(vm, _options);
        MainWindow = window;
        window.Show();
    }

    void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        if (_options.IsSnapshot)
        {
            File.WriteAllText(_options.SnapshotPath + ".error.txt", e.Exception.ToString());
            Shutdown(1);
            return;
        }
        MessageBox.Show(e.Exception.Message, "PeteKLink", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
