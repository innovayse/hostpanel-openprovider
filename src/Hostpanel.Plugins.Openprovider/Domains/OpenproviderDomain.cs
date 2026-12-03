using System.Globalization;
using System.Text.Json;
using Hostpanel.Plugins.Openprovider.Json;
using Hostpanel.Sdk.Plugins.Registrar;

namespace Hostpanel.Plugins.Openprovider.Domains;

/// <summary>
/// The members of the vendor's domain object (<c>domainGetDomainResponseData</c>) the plugin uses. Personal data of the
/// owner is not kept here; it is read from the customer handle when asked for.
/// </summary>
/// <param name="Id">The vendor's domain id, the plugin's <c>RegistrarRef</c>.</param>
/// <param name="FullName">The full domain name in lower case, such as <c>example.com</c>.</param>
/// <param name="Status">The vendor status code.</param>
/// <param name="CreatedAt">The creation date, or <see langword="null"/>.</param>
/// <param name="ExpiresAt">The expiration date, or <see langword="null"/>.</param>
/// <param name="IsLocked">Whether the registrar lock is on.</param>
/// <param name="IsLockable">Whether the extension supports the lock.</param>
/// <param name="AutoRenew">The autorenew value: <c>on</c>, <c>off</c> or <c>default</c>.</param>
/// <param name="IsPrivacyEnabled">Whether WHOIS privacy is on.</param>
/// <param name="IsPrivacyAllowed">Whether the extension allows WHOIS privacy.</param>
/// <param name="Nameservers">The nameserver host names, in lower case.</param>
/// <param name="OwnerHandle">The owner customer handle, or <see langword="null"/>.</param>
internal sealed record OpenproviderDomain(
    long Id,
    string FullName,
    string? Status,
    DateTimeOffset? CreatedAt,
    DateTimeOffset? ExpiresAt,
    bool IsLocked,
    bool IsLockable,
    string? AutoRenew,
    bool IsPrivacyEnabled,
    bool IsPrivacyAllowed,
    IReadOnlyList<string> Nameservers,
    string? OwnerHandle)
{
    /// <summary>Gets the reference the host keeps for the domain.</summary>
    internal string RegistrarRef => Id.ToString(CultureInfo.InvariantCulture);

    /// <summary>Reads a domain object.</summary>
    /// <param name="data">The object.</param>
    /// <returns>The domain, or <see langword="null"/> when it has no id or no name.</returns>
    internal static OpenproviderDomain? Read(JsonElement data)
    {
        var id = JsonReading.Long(data, "id");
        var domain = JsonReading.Member(data, "domain");
        if (id is null or <= 0 || domain is null)
        {
            return null;
        }

        var name = JsonReading.String(domain.Value, "name");
        var extension = JsonReading.String(domain.Value, "extension");
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(extension))
        {
            return null;
        }

        var nameservers = JsonReading.Array(data, "name_servers")
            .Select(item => JsonReading.String(item, "name"))
            .Where(host => !string.IsNullOrWhiteSpace(host))
            .Select(host => (host ?? string.Empty).Trim().TrimEnd('.').ToLowerInvariant())
            .ToList();

        return new OpenproviderDomain(
            id.Value,
            (name + "." + extension).ToLowerInvariant(),
            JsonReading.String(data, "status"),
            JsonReading.Date(data, "creation_date"),
            JsonReading.Date(data, "expiration_date"),
            JsonReading.Bool(data, "is_locked") ?? false,
            JsonReading.Bool(data, "is_lockable") ?? false,
            JsonReading.String(data, "autorenew"),
            JsonReading.Bool(data, "is_private_whois_enabled") ?? false,
            JsonReading.Bool(data, "is_private_whois_allowed") ?? false,
            nameservers,
            JsonReading.String(data, "owner_handle"));
    }

    /// <summary>Builds the order answer for this domain.</summary>
    /// <returns>The order: complete when the domain is active, otherwise still to be polled.</returns>
    internal RegistrarOrder ToOrder()
    {
        var active = OpenproviderDomainStatus.IsActive(Status);
        return new RegistrarOrder(RegistrarRef, active ? ExpiresAt : null, !active);
    }
}
