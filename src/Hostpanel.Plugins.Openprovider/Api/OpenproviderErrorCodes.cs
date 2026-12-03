namespace Hostpanel.Plugins.Openprovider.Api;

/// <summary>
/// The vendor error codes the plugin acts on, from Openprovider's "API Error Codes" page. A code not listed here is a
/// refusal with no specific reason.
/// </summary>
internal static class OpenproviderErrorCodes
{
    /// <summary>Authentication or authorization failed.</summary>
    internal const int AuthenticationFailed = 196;

    /// <summary>Login failed.</summary>
    internal const int LoginFailed = 900;

    /// <summary>Invalid user name.</summary>
    internal const int InvalidUsername = 10002;

    /// <summary>Invalid password.</summary>
    internal const int InvalidPassword = 10004;

    /// <summary>The calling address is refused by the account's allow or block list.</summary>
    internal const int AccessDenied = 10005;

    /// <summary>The domain is not in the account.</summary>
    internal const int DomainNotInAccount = 320;

    /// <summary>The domain is not under the account.</summary>
    internal const int DomainNotUnderAccount = 365;

    /// <summary>The domain is not registered with Openprovider.</summary>
    internal const int DomainNotWithOpenprovider = 500;

    /// <summary>The registry does not know the domain.</summary>
    internal const int DomainUnknownToRegistry = 353;

    /// <summary>The domain is already in the account.</summary>
    internal const int DomainAlreadyInAccount = 326;

    /// <summary>The reseller cannot add a duplicate domain.</summary>
    internal const int DuplicateDomain = 346;

    /// <summary>The domain is already registered in Openprovider.</summary>
    internal const int DomainAlreadyAtOpenprovider = 362;

    /// <summary>The domain is not free.</summary>
    internal const int DomainNotFree = 311;

    /// <summary>Not enough credit.</summary>
    internal const int CreditTooLow = 310;

    /// <summary>The balance is insufficient.</summary>
    internal const int BalanceTooLow = 920;

    /// <summary>The authorization code is incorrect or missing.</summary>
    internal const int AuthCodeMissing = 318;

    /// <summary>The authorization code is incorrect.</summary>
    internal const int AuthCodeIncorrect = 358;

    /// <summary>The authorization code has expired.</summary>
    internal const int AuthCodeExpired = 352;

    /// <summary>The extension cannot be transferred.</summary>
    internal const int ExtensionNotTransferable = 322;

    /// <summary>The owner prohibits the transfer.</summary>
    internal const int TransferProhibited = 369;

    /// <summary>The domain was created or transferred less than 60 days ago.</summary>
    internal const int TransferTooSoon = 19004;

    /// <summary>The domain is locked at the current registrar.</summary>
    internal const int DomainLocked = 328;

    /// <summary>Invalid nameserver host name.</summary>
    internal const int NameserverHostInvalid = 226;

    /// <summary>Invalid nameserver IPv4 address.</summary>
    internal const int NameserverAddressInvalid = 227;

    /// <summary>A nameserver is invalid or given twice.</summary>
    internal const int NameserverDuplicate = 222;

    /// <summary>The nameserver is not known to Openprovider.</summary>
    internal const int NameserverUnknown = 224;

    /// <summary>The handle is not recognized.</summary>
    internal const int HandleUnknown = 193;

    /// <summary>The handle is invalid.</summary>
    internal const int HandleInvalid = 195;

    /// <summary>The customer handle was not found.</summary>
    internal const int CustomerNotFound = 176;

    /// <summary>The extension does not exist.</summary>
    internal const int ExtensionUnknown = 307;

    /// <summary>The extension is not enabled for the account.</summary>
    internal const int ExtensionNotEnabled = 15001;

    /// <summary>Tells whether a code means the credentials or the token were refused.</summary>
    /// <param name="code">The vendor code.</param>
    /// <returns><see langword="true"/> for an authentication failure.</returns>
    internal static bool IsAuthentication(int code)
    {
        return code is AuthenticationFailed or LoginFailed or InvalidUsername or InvalidPassword or AccessDenied;
    }

    /// <summary>Tells whether a code means the account does not hold the domain.</summary>
    /// <param name="code">The vendor code.</param>
    /// <returns><see langword="true"/> for a domain that is not found.</returns>
    internal static bool IsDomainNotFound(int code)
    {
        return code is DomainNotInAccount or DomainNotUnderAccount or DomainNotWithOpenprovider or DomainUnknownToRegistry;
    }

    /// <summary>Tells whether a code means the domain already exists, in this account or elsewhere.</summary>
    /// <param name="code">The vendor code.</param>
    /// <returns><see langword="true"/> for a domain that already exists.</returns>
    internal static bool IsDomainTaken(int code)
    {
        return code is DomainAlreadyInAccount or DuplicateDomain or DomainAlreadyAtOpenprovider or DomainNotFree;
    }
}
