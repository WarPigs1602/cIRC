using CIrc.Core.Capabilities;
using Xunit;

namespace CIrc.Core.Tests.Capabilities;

public class CapabilitySetTests
{
    [Fact]
    public void AddAvailable_Stores_Values()
    {
        var set = new CapabilitySet();
        set.AddAvailable("sasl=PLAIN,SCRAM-SHA-256 multi-prefix message-tags");

        Assert.True(set.IsAvailable("sasl"));
        Assert.Equal("PLAIN,SCRAM-SHA-256", set.GetValue("sasl"));
        Assert.True(set.IsAvailable("multi-prefix"));
    }

    [Fact]
    public void GetSaslMechanisms_Splits_Comma_List()
    {
        var set = new CapabilitySet();
        set.AddAvailable("sasl=PLAIN,SCRAM-SHA-256");

        var mechanisms = set.GetSaslMechanisms();

        Assert.Equal(new[] { "PLAIN", "SCRAM-SHA-256" }, mechanisms);
    }

    [Fact]
    public void ComputeRequests_Returns_Only_Available()
    {
        var set = new CapabilitySet();
        set.AddAvailable("sasl multi-prefix message-tags");

        var requests = set.ComputeRequests(new[] { "sasl", "multi-prefix", "does-not-exist" }, null);

        Assert.Contains("sasl", requests);
        Assert.Contains("multi-prefix", requests);
        Assert.DoesNotContain("does-not-exist", requests);
    }

    [Fact]
    public void ComputeRequests_Excludes_Disabled()
    {
        var set = new CapabilitySet();
        set.AddAvailable("sasl multi-prefix");

        var requests = set.ComputeRequests(new[] { "sasl", "multi-prefix" }, new[] { "sasl" });

        Assert.Contains("multi-prefix", requests);
        Assert.DoesNotContain("sasl", requests);
    }

    [Fact]
    public void ChunkRequests_Splits_Long_Requests()
    {
        var items = new[] { "aaaa", "bbbb", "cccc", "dddd" };
        var chunks = CapabilitySet.ChunkRequests(items, 10).ToList();

        Assert.True(chunks.Count > 1);
        Assert.All(chunks, c => Assert.True(c.Length <= 10));
    }

    [Fact]
    public void Acknowledge_Enables_Capability()
    {
        var set = new CapabilitySet();
        set.AddAvailable("sasl");
        set.MarkRequested(new[] { "sasl" });
        set.Acknowledge("sasl");

        Assert.True(set.IsEnabled("sasl"));
    }
}
