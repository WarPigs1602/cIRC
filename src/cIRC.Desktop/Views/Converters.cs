using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Media;
using CIrc.Core.Localization;
using System.Linq;

namespace CIrc.Desktop.Views;

/// <summary>
/// Small, statically accessible value converters used by the XAML bindings.
/// </summary>
public static class Converters
{
    public static readonly IValueConverter IsPositive =
        new FuncValueConverter<int, bool>(value => value > 0);

    public static readonly IValueConverter IsNotEmpty =
        new FuncValueConverter<string?, bool>(value => !string.IsNullOrEmpty(value));

    public static readonly IValueConverter AwayForeground =
        new FuncValueConverter<bool, IBrush>(value => value ? Brushes.Gray : Brushes.White);

    public static readonly IValueConverter AwayStyle =
        new FuncValueConverter<bool, FontStyle>(value => value ? FontStyle.Italic : FontStyle.Normal);

    public static readonly IValueConverter IsNotNull =
        new FuncValueConverter<object?, bool>(value => value is not null);

    public static readonly IValueConverter IsZero =
        new FuncValueConverter<int, bool>(value => value == 0);
    public static readonly IValueConverter InverseBool =

        new FuncValueConverter<bool, bool>(value => !value);

    /// <summary>Resolves the connect/disconnect label for a network based on its status.</summary>
    public static readonly IValueConverter ConnectionActionLabel =

        new FuncValueConverter<bool?, string>(connected =>
            connected == true
                ? JsonLocalizer.Instance.Get("menu.networkDisconnect")
                : JsonLocalizer.Instance.Get("menu.networkConnect"));

    /// <summary>Makes IRC control characters (0x01–0x1F) visible using caret notation (^B, ^C, …)
    /// so raw formatting codes in topics are shown instead of being swallowed by the renderer.</summary>
    public static readonly IValueConverter ControlCodesVisible =
        new FuncValueConverter<string?, string?>(value =>
        {
            if (string.IsNullOrEmpty(value))
            {
                return value;
            }

            var builder = new System.Text.StringBuilder(value.Length);
            foreach (var c in value)
            {
                if (c < 0x20)
                {
                    builder.Append('^');
                    builder.Append((char)(c ^ 0x40));
                }
                else
                {
                    builder.Append(c);
                }
            }

            return builder.ToString();
        });

    /// <summary>Collapses the nick-list column (width 200) when there is no nick list to show,
    /// so windows without a nick list do not leave an empty placeholder on the right.</summary>
    public static readonly IValueConverter NickListColumnWidth =
        new FuncValueConverter<bool, GridLength>(show => show ? new GridLength(200) : new GridLength(0));

    /// <summary>Renders the scripting enabled flag as a status-bar label.</summary>
    public static readonly IValueConverter ScriptingStatus =
        new FuncValueConverter<bool, string>(on => on ? "Scripting: On" : "Scripting: Off");

    /// <summary>Hides the nick-list column when either the channel kind or the global toggle is off.</summary>
    public static readonly IMultiValueConverter NickListColumnWidthMulti =
        new FuncMultiValueConverter<object?, GridLength>(values =>
        {
            var arr = values as object[] ?? values.ToArray();
            var show = arr.Length == 2 && arr[0] is true && arr[1] is true;
            return show ? new GridLength(200) : new GridLength(0);
        });
    /// active channel actually has a topic (windows without a topic hide the line).</summary>
    public static readonly IMultiValueConverter TopicBarVisible =
        new FuncMultiValueConverter<object?, bool>(values =>
        {
            var arr = values as object[] ?? values.ToArray();
            return arr.Length == 2 && arr[0] is true && arr[1] is string topic && !string.IsNullOrEmpty(topic);
        });
}
