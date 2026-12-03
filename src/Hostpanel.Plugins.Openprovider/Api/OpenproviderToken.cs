using Hostpanel.Sdk.Plugins.Diagnostics;

namespace Hostpanel.Plugins.Openprovider.Api;

/// <summary>A bearer token from a login, kept in memory only. The value prints as <c>***</c>.</summary>
/// <param name="Value">The token. Secret.</param>
/// <param name="RefreshAfter">When the plugin logs in again, well before the vendor's lifetime ends.</param>
internal sealed partial record OpenproviderToken([property: SecretMember] string Value, DateTimeOffset RefreshAfter);
