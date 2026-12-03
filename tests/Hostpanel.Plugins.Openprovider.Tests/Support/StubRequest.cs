namespace Hostpanel.Plugins.Openprovider.Tests.Support;

/// <summary>One request <see cref="StubHttpServer"/> received.</summary>
/// <param name="Method">The method.</param>
/// <param name="Path">The path after the API version.</param>
/// <param name="Query">The query, with its leading question mark, or empty.</param>
/// <param name="Authorization">The authorization header, or <see langword="null"/>.</param>
/// <param name="Body">The body, or <see langword="null"/>.</param>
internal sealed record StubRequest(HttpMethod Method, string Path, string Query, string? Authorization, string? Body);
