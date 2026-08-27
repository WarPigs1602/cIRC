using CIrc.Core.Irc;
using Xunit;

namespace CIrc.Core.Tests.Irc;

public class IrcIsupportTests
{
    [Fact]
    public void Parses_Prefix_Modes_And_Symbols()
    {
        var isupport = new IrcIsupport();
        isupport.ApplyToken("PREFIX=(ohv)@%+");

        Assert.Equal('@', isupport.SymbolForMode('o'));
        Assert.Equal('v', isupport.ModeForSymbol('+'));
        Assert.True(isupport.IsPrefixSymbol('@'));
        Assert.True(isupport.IsPrefixMode('h'));
        Assert.Equal(2, isupport.RankOfMode('h'));
    }

    [Fact]
    public void IsChannel_Respects_ChanTypes()
    {
        var isupport = new IrcIsupport();
        isupport.ApplyToken("CHANTYPES=#&");

        Assert.True(isupport.IsChannel("#irc"));
        Assert.True(isupport.IsChannel("&irc"));
        Assert.False(isupport.IsChannel("irc"));
    }

    [Fact]
    public void Applies_CaseMapping()
    {
        var isupport = new IrcIsupport();
        isupport.ApplyToken("CASEMAPPING=rfc1459");

        Assert.Equal(IrcCaseMapping.Rfc1459, isupport.CaseMapping);
        Assert.True(isupport.Comparer.Equals("Nick", "nick"));
    }

    [Fact]
    public void Strips_Status_Prefix_Before_Channel()
    {
        var isupport = new IrcIsupport();
        isupport.ApplyToken("PREFIX=(ov)@+");

        var target = isupport.StripStatusPrefix("@#chan", out var prefix);

        Assert.Equal("#chan", target);
        Assert.Equal("@", prefix);
    }
}
