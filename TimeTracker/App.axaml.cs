using System.IO;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using TimeTracker.Controller;
using TimeTracker.ViewModels;
using TimeTracker.Views;

namespace TimeTracker;

public class App : Application
{
    public override void Initialize()
    {
        ApplicationBrushes.Init();
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        MainWindow? window = null;
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var viewModel = new MainWindowViewModel();
            window = new MainWindow
            {
                DataContext = viewModel,
                ViewModel = viewModel,
                ShowInTaskbar = true,
                ShowActivated = true
            };

            window.UsePlacementStore(new WindowPlacementStore(Path.Combine(viewModel.AppDirectory, WindowPlacementStore.FileName)));
            desktop.MainWindow = window;
        }

        base.OnFrameworkInitializationCompleted();
    }
}