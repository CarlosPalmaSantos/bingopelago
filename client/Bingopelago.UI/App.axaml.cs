using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Bingopelago.UI.ViewModels;
using Bingopelago.UI.Views;

namespace Bingopelago.UI;

public sealed class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var main = new MainViewModel(LocalStore.Open());
            desktop.MainWindow = new MainWindow { DataContext = main };
            desktop.Exit += (_, _) => main.Shutdown();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
