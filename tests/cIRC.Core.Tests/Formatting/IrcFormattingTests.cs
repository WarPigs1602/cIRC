using CIrc.Core.Formatting;
using Xunit;

namespace CIrc.Core.Tests.Formatting;

public class IrcFormattingTests
{
    private const char Bold = '\u0002';
    private const char Color = '\u0003';
    private const char Reset = '\u000F';

    [Fact]
    public void Parse_Splits_Bold_Segment()
    {
        var text = $"{Bold}bold{Bold} normal";
        var segments = IrcFormatting.Parse(text);

        Assert.Contains(segments, s => s.Style.HasFlag(IrcTextStyle.Bold) && s.Text == "bold");
        Assert.Contains(segments, s => s.Text == " normal" && s.Style == IrcTextStyle.None);
    }

    [Fact]
    public void Parse_Handles_Color_Codes()
    {
        var text = $"{Color}04red{Reset}";
        var segments = IrcFormatting.Parse(text);

        var red = Assert.Single(segments);
        Assert.Equal(4, red.Foreground);
        Assert.Equal("red", red.Text);
    }

    [Fact]
    public void Strip_Removes_Control_Characters()
    {
        var text = $"{Bold}bold{Color}04red{Reset} normal";
        Assert.Equal("boldred normal", IrcFormatting.Strip(text));
    }

    [Fact]
    public void ColorToHex_Returns_Palette_Entry()
    {
        Assert.Equal("000000", IrcFormatting.ColorToHex(1));
        Assert.Null(IrcFormatting.ColorToHex(9999));
    }

    [Fact]
    public void Colored_Wraps_With_Control_Codes()
    {
        var wrapped = IrcFormatting.Colored("x", 4);
        Assert.StartsWith($"{Color}", wrapped);
    }
}
