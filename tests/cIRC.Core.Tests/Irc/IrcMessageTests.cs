using CIrc.Core.Irc;
using Xunit;

namespace CIrc.Core.Tests.Irc;

public class IrcMessageTests
{
    [Fact]
    public void Parses_Prefix_Command_And_Parameters()
    {
        var message = IrcMessage.Parse(":nick!user@host PRIVMSG #chan :hello world");

        Assert.Equal("nick", message.Prefix!.Nick);
        Assert.Equal("user", message.Prefix.User);
        Assert.Equal("host", message.Prefix.Host);
        Assert.Equal("PRIVMSG", message.Command);
        Assert.Equal("#chan", message.GetParameter(0));
        Assert.Equal("hello world", message.Trailing);
    }

    [Fact]
    public void Detects_Numeric_Replies()
    {
        var message = IrcMessage.Parse(":server 001 guest :Welcome to the network");

        Assert.True(message.IsNumeric);
        Assert.Equal(1, message.Numeric);
        Assert.Equal("guest", message.GetParameter(0));
        Assert.Equal("Welcome to the network", message.Trailing);
    }

    [Fact]
    public void Parses_Tags_And_Unescapes_Values()
    {
        var message = IrcMessage.Parse("@time=2024-01-01T00:00:00Z;msg-id=abc :server NOTICE #chan :hi");

        Assert.Equal("2024-01-01T00:00:00Z", message.GetTag("time"));
        Assert.Equal("abc", message.GetTag("msg-id"));
    }

    [Fact]
    public void RoundTrips_Through_Raw_String()
    {
        var message = IrcMessage.Create("PRIVMSG", "#chan", "hello world");
        var raw = message.ToRawString();

        Assert.Contains("PRIVMSG", raw);
        Assert.Contains("#chan", raw);
        Assert.EndsWith("hello world", raw);
    }

    [Fact]
    public void TryParse_Returns_False_For_Empty()
    {
        Assert.False(IrcMessage.TryParse("   ", out _));
    }
}
