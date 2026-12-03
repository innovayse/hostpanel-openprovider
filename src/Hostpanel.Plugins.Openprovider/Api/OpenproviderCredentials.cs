using Hostpanel.Sdk.Plugins.Diagnostics;

namespace Hostpanel.Plugins.Openprovider.Api;

/// <summary>
/// The account a call runs against, resolved from the host's <c>RegistrarConnection</c>: the API address and the user
/// name and password exchanged for a bearer token. The user name and password print as <c>***</c>.
/// </summary>
/// <param name="BaseUri">The HTTPS address of the API version, ending with a slash.</param>
/// <param name="Username">The API user name. Secret.</param>
/// <param name="Password">The API password. Secret.</param>
/// <param name="ClientIp">The allow-listed address sent at login, or <see langword="null"/>.</param>
internal sealed partial record OpenproviderCredentials(
    Uri BaseUri,
    [property: SecretMember] string Username,
    [property: SecretMember] string Password,
    string? ClientIp);
