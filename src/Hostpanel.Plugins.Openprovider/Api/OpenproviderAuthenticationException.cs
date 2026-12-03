namespace Hostpanel.Plugins.Openprovider.Api;

/// <summary>
/// Thrown inside the plugin when Openprovider refuses the saved credentials. The plugin turns it into an
/// <c>AccessDenied</c> refusal or an <c>AuthenticationFailed</c> connection test, so it never reaches the host.
/// </summary>
internal sealed class OpenproviderAuthenticationException : Exception
{
    /// <summary>Initializes the exception with a fixed message that names no credential.</summary>
    internal OpenproviderAuthenticationException()
        : base("Openprovider refused the saved credentials.")
    {
    }
}
