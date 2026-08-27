using CIrc.Core.Text;
using Xunit;

namespace CIrc.Core.Tests.Text;

public class EmojiTests
{
    [Fact]
    public void Expand_Replaces_Known_Shortcode()
    {
        var result = EmojiShortcodes.Expand("hello :smile: world");

        Assert.Contains("😄", result);
        Assert.DoesNotContain(":smile:", result);
    }

    [Fact]
    public void Expand_Leaves_Unknown_Shortcodes()
    {
        var result = EmojiShortcodes.Expand("text :notarealshortcode: text");

        Assert.Contains(":notarealshortcode:", result);
    }

    [Fact]
    public void Search_Finds_Matching_Emoji()
    {
        var results = EmojiShortcodes.Search("smile");

        Assert.NotEmpty(results);
        Assert.All(results, r => Assert.Contains("smile", r.Name, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Count_Is_Positive()
    {
        Assert.True(EmojiShortcodes.Count > 0);
    }
}
