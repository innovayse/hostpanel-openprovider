namespace Hostpanel.Plugins.Openprovider.Api;

/// <summary>
/// Thrown when the outcome of a call is unknown: the API answered a server error, a redirect, or a body that is not the
/// documented envelope. The host retries, which is safe because every order looks the domain up first. The message is
/// fixed and never carries the vendor's text, the address or a credential.
/// </summary>
public sealed class OpenproviderUnavailableException : Exception
{
    /// <summary>The fixed message.</summary>
    private const string FixedMessage = "Openprovider did not give a usable answer; the outcome of the call is unknown.";

    /// <summary>Initializes the exception with its fixed message.</summary>
    public OpenproviderUnavailableException()
        : base(FixedMessage)
    {
    }
}
