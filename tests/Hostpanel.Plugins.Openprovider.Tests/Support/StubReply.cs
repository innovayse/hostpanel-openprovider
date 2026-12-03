using System.Net;

namespace Hostpanel.Plugins.Openprovider.Tests.Support;

/// <summary>One queued reply of <see cref="StubHttpServer"/>.</summary>
/// <param name="Status">The HTTP status.</param>
/// <param name="Json">The body.</param>
/// <param name="Hang">Whether the reply never comes.</param>
/// <param name="Delay">How long the reply waits before it is sent.</param>
internal sealed record StubReply(HttpStatusCode Status, string Json, bool Hang, TimeSpan Delay = default);
