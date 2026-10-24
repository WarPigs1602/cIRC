using System.Reflection;
using Avalonia.Controls;
using CIrc.Core.Localization;

namespace CIrc.Desktop.Views;

public sealed partial class WelcomeView : UserControl
{
    public WelcomeView()
    {
        InitializeComponent();

        var version = Assembly.GetExecutingAssembly().GetName().Version;
        VersionText.Text = JsonLocalizer.Instance.Format("dialog.aboutVersion", version?.ToString() ?? "1.0.0");
    }
}
