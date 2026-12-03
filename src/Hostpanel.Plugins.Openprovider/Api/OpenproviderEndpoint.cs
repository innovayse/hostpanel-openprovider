using System.Net;
using Hostpanel.Sdk.Plugins.Registrar;

namespace Hostpanel.Plugins.Openprovider.Api;

/// <summary>
/// Turns the host's <see cref="RegistrarConnection"/> into <see cref="OpenproviderCredentials"/>, refusing any setup that
/// would send the credentials somewhere unsafe: plain HTTP, user info or a query in the address, or the live API in test
/// mode.
/// </summary>
internal static class OpenproviderEndpoint
{
    /// <summary>The live REST API, version 1 (the vendor is switching <c>/v1beta</c> off).</summary>
    internal static readonly Uri LiveBaseUri = new("https://api.openprovider.eu/v1/");

    /// <summary>The host name of the live API, refused as the address of test mode.</summary>
    private const string LiveHost = "api.openprovider.eu";

    /// <summary>The longest user name or password accepted, so a pasted file never reaches the vendor.</summary>
    private const int MaxCredentialLength = 256;

    /// <summary>Resolves the credentials of a call.</summary>
    /// <param name="connection">The connection the host sent.</param>
    /// <returns>The credentials, or <see langword="null"/> when the plugin is not configured safely.</returns>
    internal static OpenproviderCredentials? Resolve(RegistrarConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);

        var username = connection.AccountName;
        var password = connection.ApiKey;
        if (!IsCredential(username) || !IsCredential(password) || username is null || password is null)
        {
            return null;
        }

        var baseUri = ResolveBaseUri(connection.ApiUrl, connection.TestMode);
        if (baseUri is null)
        {
            return null;
        }

        string? clientIp = null;
        if (!string.IsNullOrWhiteSpace(connection.ClientIp))
        {
            clientIp = connection.ClientIp.Trim();
            if (!IPAddress.TryParse(clientIp, out _))
            {
                return null;
            }
        }

        return new OpenproviderCredentials(baseUri, username.Trim(), password, clientIp);
    }

    /// <summary>Chooses the API address: the saved one when it is safe, otherwise the live default outside test mode.</summary>
    /// <param name="apiUrl">The saved address, or <see langword="null"/>.</param>
    /// <param name="testMode">Whether the sandbox was asked for.</param>
    /// <returns>The address ending with a slash, or <see langword="null"/> when none is safe to use.</returns>
    private static Uri? ResolveBaseUri(string? apiUrl, bool testMode)
    {
        if (string.IsNullOrWhiteSpace(apiUrl))
        {
            // Test mode never falls back to the live API: without a sandbox address the plugin is not configured.
            return testMode ? null : LiveBaseUri;
        }

        if (!Uri.TryCreate(apiUrl.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment))
        {
            return null;
        }

        if (testMode && string.Equals(uri.Host, LiveHost, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var text = uri.GetLeftPart(UriPartial.Path);
        return new Uri(text.EndsWith('/') ? text : text + "/");
    }

    /// <summary>Tells whether a saved credential is present and of a sane length.</summary>
    /// <param name="value">The saved value.</param>
    /// <returns><see langword="true"/> when it can be sent.</returns>
    private static bool IsCredential(string? value)
    {
        return !string.IsNullOrWhiteSpace(value) && value.Length <= MaxCredentialLength;
    }
}
