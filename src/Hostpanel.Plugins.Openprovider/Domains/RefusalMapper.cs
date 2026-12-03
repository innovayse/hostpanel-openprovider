using Hostpanel.Plugins.Openprovider.Api;
using Hostpanel.Sdk.Plugins.Enums;

namespace Hostpanel.Plugins.Openprovider.Domains;

/// <summary>Maps a vendor error code to the host's refusal reason. The vendor's text is never carried.</summary>
internal static class RefusalMapper
{
    /// <summary>Maps a vendor error code.</summary>
    /// <param name="code">The vendor code.</param>
    /// <returns>The refusal reason; <see cref="RegistrarRefusalReason.Other"/> for a code with no specific meaning.</returns>
    internal static RegistrarRefusalReason ToReason(int code)
    {
        return code switch
        {
            OpenproviderErrorCodes.CreditTooLow or OpenproviderErrorCodes.BalanceTooLow
                => RegistrarRefusalReason.InsufficientFunds,
            OpenproviderErrorCodes.AuthCodeMissing or OpenproviderErrorCodes.AuthCodeIncorrect or OpenproviderErrorCodes.AuthCodeExpired
                => RegistrarRefusalReason.EppCodeInvalid,
            OpenproviderErrorCodes.ExtensionNotTransferable or OpenproviderErrorCodes.TransferProhibited
                or OpenproviderErrorCodes.TransferTooSoon or OpenproviderErrorCodes.DomainLocked
                => RegistrarRefusalReason.TransferNotAllowed,
            OpenproviderErrorCodes.NameserverHostInvalid or OpenproviderErrorCodes.NameserverAddressInvalid
                or OpenproviderErrorCodes.NameserverDuplicate or OpenproviderErrorCodes.NameserverUnknown
                => RegistrarRefusalReason.NameserverInvalid,
            OpenproviderErrorCodes.HandleUnknown or OpenproviderErrorCodes.HandleInvalid or OpenproviderErrorCodes.CustomerNotFound
                => RegistrarRefusalReason.ContactInvalid,
            OpenproviderErrorCodes.ExtensionUnknown or OpenproviderErrorCodes.ExtensionNotEnabled
                => RegistrarRefusalReason.TldNotSupported,
            OpenproviderErrorCodes.DomainNotFree or OpenproviderErrorCodes.DomainAlreadyAtOpenprovider
                or OpenproviderErrorCodes.DuplicateDomain or OpenproviderErrorCodes.DomainAlreadyInAccount
                => RegistrarRefusalReason.DomainUnavailable,
            _ when OpenproviderErrorCodes.IsAuthentication(code) => RegistrarRefusalReason.AccessDenied,
            _ => RegistrarRefusalReason.Other,
        };
    }
}
