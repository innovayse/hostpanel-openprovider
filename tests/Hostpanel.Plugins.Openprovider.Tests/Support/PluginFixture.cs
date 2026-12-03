using Hostpanel.Plugins.Openprovider.Api;
using Hostpanel.Sdk.Plugins.Registrar;
using Microsoft.Extensions.Logging.Abstractions;

namespace Hostpanel.Plugins.Openprovider.Tests.Support;

/// <summary>Builds the plugin on a stub and the contexts the tests send.</summary>
internal static class PluginFixture
{
    /// <summary>The API user name of the tests.</summary>
    internal const string Username = "reseller@example.com";

    /// <summary>The API password of the tests.</summary>
    internal const string Password = "S3cret-Passw0rd!";

    /// <summary>A live connection with saved credentials.</summary>
    internal static RegistrarConnection Connection { get; } = new(Username, Password, null, null, false);

    /// <summary>The registrant of the tests.</summary>
    internal static RegistrarContact Contact { get; } = new(
        "John", "Doe", null, "john@example.com", "+1.5555551234", "1 Main St", null, "Springfield", "IL", "62701", "US");

    /// <summary>The domain of the tests as the host addresses it.</summary>
    internal static RegistrarDomain Domain { get; } = new("example.com", VendorReplies.DomainId.ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>Builds the plugin on a stub.</summary>
    /// <param name="server">The stub.</param>
    /// <param name="timeout">The request deadline; thirty seconds when omitted.</param>
    /// <returns>The plugin.</returns>
    internal static OpenproviderRegistrarPlugin Create(StubHttpServer server, TimeSpan? timeout = null)
    {
        return new OpenproviderRegistrarPlugin(
            new StubTransport(server),
            NullLogger<OpenproviderRegistrarPlugin>.Instance,
            TimeProvider.System,
            timeout is null ? OpenproviderTimeouts.Default : new OpenproviderTimeouts(timeout.Value));
    }

    /// <summary>A registration of example.com for one year.</summary>
    /// <returns>The context.</returns>
    internal static RegistrarRegisterContext Register()
    {
        return new RegistrarRegisterContext(Connection, "example.com", 1, false, true, ["ns1.example.net", "ns2.example.net"], Contact);
    }
}
