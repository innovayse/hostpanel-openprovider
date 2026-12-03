using Hostpanel.Sdk.Plugins.Provisioning;

namespace Hostpanel.Plugins.Openprovider.Tests.Support;

/// <summary>A transport whose clients send to <see cref="StubHttpServer"/> and, like the host's, never follow redirects.</summary>
internal sealed class StubTransport : IPanelTransport
{
    /// <summary>The stub every client sends to.</summary>
    private readonly StubHttpServer _server;

    /// <summary>Initializes the transport.</summary>
    /// <param name="server">The stub.</param>
    internal StubTransport(StubHttpServer server)
    {
        _server = server;
    }

    /// <inheritdoc />
    public HttpClient CreateClient()
    {
        return new HttpClient(_server, disposeHandler: false);
    }
}
