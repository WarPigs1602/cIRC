using CIrc.Core.Localization;

namespace CIrc.Desktop.Views;

/// <summary>
/// XAML entry point for translations. <c>ui:Tr.Instance</c> resolves to the shared
/// <see cref="JsonLocalizer.Instance"/> so the menu and the runtime localiser are the same object.
/// Usage: <c>Text="{Binding Source={x:Static ui:Tr.Instance}, Path=[menu.file]}"</c>
/// </summary>
public static class Tr
{
    public static JsonLocalizer Instance => JsonLocalizer.Instance;
}
