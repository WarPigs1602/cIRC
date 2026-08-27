using CIrc.Core.Sasl;
using Xunit;

namespace CIrc.Core.Tests.Sasl;

public class SaslTests
{
    private static SaslCredentials PasswordCredentials =>
        new() { Username = "user", Password = "secret" };

    [Fact]
    public void Select_Prefers_Scram_Over_Plain()
    {
        var advertised = new List<string> { "PLAIN", "SCRAM-SHA-256" };

        var chosen = SaslMechanismSelector.Select(advertised, SaslMechanismSelector.DefaultPreferences, PasswordCredentials, new HashSet<string>());

        Assert.Equal("SCRAM-SHA-256", chosen);
    }

    [Fact]
    public void Select_Returns_Null_When_Nothing_Usable()
    {
        var advertised = new List<string> { "EXTERNAL" };
        var credentials = new SaslCredentials(); // no cert, no password

        var chosen = SaslMechanismSelector.Select(advertised, SaslMechanismSelector.DefaultPreferences, credentials, new HashSet<string>());

        Assert.Null(chosen);
    }

    [Fact]
    public void Create_Plain_Returns_Initial_Response()
    {
        var mechanism = SaslMechanismSelector.Create("PLAIN", PasswordCredentials);

        Assert.NotNull(mechanism);
        Assert.NotNull(mechanism!.GetInitialResponse());
    }

    [Fact]
    public void Scram_Sha256_Produces_Initial_Response()
    {
        var mechanism = new ScramMechanism(ScramMechanism.Sha256, PasswordCredentials);

        var response = mechanism.GetInitialResponse();

        Assert.NotNull(response);
        Assert.True(response!.Length > 0);
        Assert.True(mechanism.HasInitialResponse);
    }

    [Fact]
    public void Scram_Sha512_Produces_Initial_Response()
    {
        var mechanism = new ScramMechanism(ScramMechanism.Sha512, PasswordCredentials);

        Assert.NotNull(mechanism.GetInitialResponse());
    }
}
