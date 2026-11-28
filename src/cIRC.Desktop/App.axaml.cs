using System;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Avalonia.Threading;
using CIrc.Core.Client;
using CIrc.Core.Configuration;
using CIrc.Core.Localization;
using CIrc.Desktop.ViewModels;
using CIrc.Desktop.Views;
using CIrc.Scripting.Lua;

namespace CIrc.Desktop;

public partial class App : Application
{
    /// <summary>The active client configuration, available to views for rendering decisions.</summary>
    public static ClientConfiguration? Configuration { get; private set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var configManager = new ConfigurationManager();
            configManager.Load();
            configManager.EnableHotReload();
            Configuration = configManager.Configuration;

            var localizer = JsonLocalizer.Instance;
            localizer.SetLanguage(configManager.Configuration.Language);
            var hub = new IrcHub(configManager, localizer);
            hub.RegisterScriptEngine(new LuaEngine());
            hub.LoadAutoScripts();
            hub.LoadFavoriteNetworksFromConfiguration();

            var viewModel = new MainViewModel(hub);

            RequestedThemeVariant = configManager.Configuration.Appearance.Theme.Equals("Light", StringComparison.OrdinalIgnoreCase)
                ? ThemeVariant.Light
                : configManager.Configuration.Appearance.Theme.Equals("System", StringComparison.OrdinalIgnoreCase)
                    ? ThemeVariant.Default
                    : ThemeVariant.Dark;

            var mainWindow = new MainWindow { DataContext = viewModel };
            mainWindow.Icon = AppLogo.CreateWindowIcon();

            configManager.Reloaded += (_, reloaded) =>
            {
                Dispatcher.UIThread.Post(() =>
                {
                    Configuration = reloaded;
                    localizer.SetLanguage(reloaded.Language);
                    _ = hub.ApplyNetworkConfigurationAsync();
                    mainWindow.ApplyAppearance();
                });
            };

            desktop.MainWindow = mainWindow;
            mainWindow.Show();

            _ = viewModel.AutoConnectAsync();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
