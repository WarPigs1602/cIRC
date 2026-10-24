using Avalonia.Controls;

namespace CIrc.Desktop.Views;

internal static class DialogExtensions
{
    // Gives a dialog its own taskbar entry and the owner's icon.
    public static T WithTaskbarEntry<T>(this T dialog, Window owner) where T : Window
    {
        dialog.ShowInTaskbar = true;
        dialog.Icon ??= owner.Icon;
        return dialog;
    }
}
