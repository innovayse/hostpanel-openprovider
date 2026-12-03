using System.Globalization;
using System.Text.Json.Nodes;
using Hostpanel.Plugins.Openprovider.Api;
using Hostpanel.Plugins.Openprovider.Contacts;
using Hostpanel.Plugins.Openprovider.Dns;
using Hostpanel.Plugins.Openprovider.Json;
using Hostpanel.Sdk.Plugins.Registrar;

namespace Hostpanel.Plugins.Openprovider.Domains;

/// <summary>
/// The vendor calls the operations share, each against one documented endpoint: finding a domain, reading and writing
/// customer handles, changing a domain and reading or changing its DNS zone.
/// </summary>
internal sealed class OpenproviderAccount
{
    /// <summary>How many domains a name lookup reads; a full name matches one domain, the rest is margin.</summary>
    private const int NameLookupLimit = 10;

    /// <summary>How many customers with the same e-mail address are compared before a new handle is created.</summary>
    private const int HandleLookupLimit = 5;

    /// <summary>The page size of a record listing, the vendor's documented maximum.</summary>
    private const int RecordPageSize = 500;

    /// <summary>The most record pages read, so a misbehaving answer cannot loop forever.</summary>
    private const int MaxRecordPages = 20;

    /// <summary>The API client.</summary>
    private readonly OpenproviderApi _api;

    /// <summary>Initializes the account calls.</summary>
    /// <param name="api">The API client.</param>
    internal OpenproviderAccount(OpenproviderApi api)
    {
        ArgumentNullException.ThrowIfNull(api);
        _api = api;
    }

    /// <summary>Finds a domain of the account by its full name (<c>GET /domains?full_name=</c>).</summary>
    /// <param name="credentials">The account.</param>
    /// <param name="name">The domain name.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The lookup.</returns>
    internal async Task<DomainLookup> FindByNameAsync(OpenproviderCredentials credentials, DomainName name, CancellationToken ct)
    {
        var path = "domains?full_name=" + Uri.EscapeDataString(name.FullName)
            + "&limit=" + NameLookupLimit.ToString(CultureInfo.InvariantCulture);
        var reply = await _api.GetAsync(credentials, path, ct);
        if (!reply.IsSuccess)
        {
            return OpenproviderErrorCodes.IsDomainNotFound(reply.Code) ? DomainLookup.Missing : new DomainLookup(null, reply.Code);
        }

        var match = JsonReading.Array(reply.Data, "results")
            .Select(OpenproviderDomain.Read)
            .FirstOrDefault(domain => domain is not null && domain.FullName == name.FullName);
        return match is null ? DomainLookup.Missing : new DomainLookup(match, 0);
    }

    /// <summary>
    /// Reads a domain by the reference the host keeps (<c>GET /domains/{id}</c>), and only answers it when its name is the
    /// one the host addresses, so a wrong reference never acts on another domain.
    /// </summary>
    /// <param name="credentials">The account.</param>
    /// <param name="domain">The host's domain.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The lookup.</returns>
    internal async Task<DomainLookup> GetAsync(OpenproviderCredentials credentials, RegistrarDomain domain, CancellationToken ct)
    {
        var name = DomainName.Parse(domain.Name);
        if (name is null
            || !long.TryParse(domain.RegistrarRef, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            || id <= 0)
        {
            return DomainLookup.Missing;
        }

        var reply = await _api.GetAsync(credentials, "domains/" + id.ToString(CultureInfo.InvariantCulture), ct);
        if (!reply.IsSuccess)
        {
            return OpenproviderErrorCodes.IsDomainNotFound(reply.Code) ? DomainLookup.Missing : new DomainLookup(null, reply.Code);
        }

        var found = OpenproviderDomain.Read(reply.Data);
        return found is not null && found.Id == id && found.FullName == name.FullName
            ? new DomainLookup(found, 0)
            : DomainLookup.Missing;
    }

    /// <summary>Changes members of a domain (<c>PUT /domains/{id}</c>).</summary>
    /// <param name="credentials">The account.</param>
    /// <param name="domain">The domain.</param>
    /// <param name="changes">The members to change.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The vendor's answer.</returns>
    internal Task<OpenproviderReply> UpdateDomainAsync(
        OpenproviderCredentials credentials,
        OpenproviderDomain domain,
        JsonObject changes,
        CancellationToken ct)
    {
        changes["id"] = domain.Id;
        return _api.SendAsync(credentials, HttpMethod.Put, "domains/" + domain.RegistrarRef, changes, ct);
    }

    /// <summary>Creates a customer handle for a contact (<c>POST /customers</c>).</summary>
    /// <param name="credentials">The account.</param>
    /// <param name="contact">A contact that passed validation.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The new handle, or the vendor's refusal code.</returns>
    private async Task<(string? Handle, int RefusalCode)> CreateHandleAsync(
        OpenproviderCredentials credentials,
        RegistrarContact contact,
        CancellationToken ct)
    {
        var reply = await _api.SendAsync(credentials, HttpMethod.Post, "customers", ContactMapper.ToCreateRequest(contact), ct);
        if (!reply.IsSuccess)
        {
            return (null, reply.Code);
        }

        var handle = JsonReading.String(reply.Data, "handle");
        if (string.IsNullOrWhiteSpace(handle))
        {
            throw new OpenproviderUnavailableException();
        }

        return (handle, 0);
    }

    /// <summary>
    /// Returns the handle of a customer that already holds exactly this contact, or creates one. The vendor has no
    /// idempotency key, so a retried order (the first one timed out after its handles were made) reuses the handles it made
    /// before instead of leaving a duplicate set behind. The listing is only a hint: a handle is reused only after its
    /// stored details are read back and agree on every member, and a failed listing falls back to creating.
    /// </summary>
    /// <param name="credentials">The account.</param>
    /// <param name="contact">A contact that passed validation.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The handle, or the vendor's refusal code.</returns>
    internal async Task<(string? Handle, int RefusalCode)> FindOrCreateHandleAsync(
        OpenproviderCredentials credentials,
        RegistrarContact contact,
        CancellationToken ct)
    {
        var path = "customers?email_pattern=" + Uri.EscapeDataString(contact.Email.Trim())
            + "&limit=" + HandleLookupLimit.ToString(CultureInfo.InvariantCulture);
        var listing = await _api.GetAsync(credentials, path, ct);
        if (listing.IsSuccess)
        {
            var candidates = JsonReading.Array(listing.Data, "results")
                .Select(item => JsonReading.String(item, "handle"))
                .Where(handle => !string.IsNullOrWhiteSpace(handle))
                .Take(HandleLookupLimit)
                .ToList();
            foreach (var candidate in candidates)
            {
                var stored = await GetContactAsync(credentials, candidate!, ct);
                if (stored.Contact is not null && ContactMapper.SameContact(stored.Contact, contact))
                {
                    return (candidate, 0);
                }
            }
        }

        return await CreateHandleAsync(credentials, contact, ct);
    }

    /// <summary>Reads the contact of a customer handle (<c>GET /customers/{handle}</c>).</summary>
    /// <param name="credentials">The account.</param>
    /// <param name="handle">The handle.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The contact, or the vendor's refusal code.</returns>
    internal async Task<(RegistrarContact? Contact, int RefusalCode)> GetContactAsync(
        OpenproviderCredentials credentials,
        string handle,
        CancellationToken ct)
    {
        var reply = await _api.GetAsync(credentials, "customers/" + Uri.EscapeDataString(handle), ct);
        if (!reply.IsSuccess)
        {
            return (null, reply.Code);
        }

        var contact = ContactMapper.Read(reply.Data);
        return contact is null ? throw new OpenproviderUnavailableException() : (contact, 0);
    }

    /// <summary>Changes the details of a customer handle (<c>PUT /customers/{handle}</c>).</summary>
    /// <param name="credentials">The account.</param>
    /// <param name="handle">The handle.</param>
    /// <param name="contact">A contact that passed validation.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The vendor's answer.</returns>
    internal Task<OpenproviderReply> UpdateHandleAsync(
        OpenproviderCredentials credentials,
        string handle,
        RegistrarContact contact,
        CancellationToken ct)
    {
        var body = ContactMapper.ToUpdateRequest(contact);
        body["handle"] = handle;
        return _api.SendAsync(credentials, HttpMethod.Put, "customers/" + Uri.EscapeDataString(handle), body, ct);
    }

    /// <summary>
    /// Tells whether a handle belongs to this one domain only (<c>GET /domains?contact_handle=</c>), so changing it in place
    /// cannot change the contact of another domain.
    /// </summary>
    /// <param name="credentials">The account.</param>
    /// <param name="handle">The handle.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns><see langword="true"/> when at most one domain uses it; <see langword="false"/> when more do or it is not known.</returns>
    internal async Task<bool> IsHandleExclusiveAsync(OpenproviderCredentials credentials, string handle, CancellationToken ct)
    {
        var reply = await _api.GetAsync(credentials, "domains?contact_handle=" + Uri.EscapeDataString(handle) + "&limit=2", ct);
        return reply.IsSuccess && JsonReading.Long(reply.Data, "total") is >= 0 and <= 1;
    }

    /// <summary>Reads every record of a domain's zone (<c>GET /dns/zones/{name}/records</c>), page by page.</summary>
    /// <param name="credentials">The account.</param>
    /// <param name="zone">The zone name.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The records the host manages, or the vendor's refusal code.</returns>
    internal async Task<(IReadOnlyList<RegistrarDnsRecord>? Records, int RefusalCode)> ListRecordsAsync(
        OpenproviderCredentials credentials,
        string zone,
        CancellationToken ct)
    {
        List<RegistrarDnsRecord> records = [];
        for (var page = 0; page < MaxRecordPages; page++)
        {
            var offset = page * RecordPageSize;
            var path = "dns/zones/" + Uri.EscapeDataString(zone) + "/records?limit="
                + RecordPageSize.ToString(CultureInfo.InvariantCulture) + "&offset=" + offset.ToString(CultureInfo.InvariantCulture);
            var reply = await _api.GetAsync(credentials, path, ct);
            if (!reply.IsSuccess)
            {
                return (null, reply.Code);
            }

            var items = JsonReading.Array(reply.Data, "results").ToList();
            records.AddRange(items.Select(item => DnsRecordMapper.Read(item, zone)).OfType<RegistrarDnsRecord>());

            var total = JsonReading.Long(reply.Data, "total") ?? 0;
            if (items.Count < RecordPageSize || offset + items.Count >= total)
            {
                return (records, 0);
            }
        }

        // More records than the plugin reads: answering a partial list could make a change look already applied.
        throw new OpenproviderUnavailableException();
    }

    /// <summary>Applies record changes to a zone (<c>PUT /dns/zones/{name}</c> with <c>records.add</c>, <c>update</c> or <c>remove</c>).</summary>
    /// <param name="credentials">The account.</param>
    /// <param name="name">The domain name.</param>
    /// <param name="records">The <c>records</c> member: one of <c>add</c>, <c>update</c>, <c>remove</c>.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The vendor's answer.</returns>
    internal Task<OpenproviderReply> UpdateZoneAsync(
        OpenproviderCredentials credentials,
        DomainName name,
        JsonObject records,
        CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["name"] = name.FullName,
            ["domain"] = new JsonObject { ["name"] = name.Name, ["extension"] = name.Extension },
            ["records"] = records,
        };

        return _api.SendAsync(credentials, HttpMethod.Put, "dns/zones/" + Uri.EscapeDataString(name.FullName), body, ct);
    }
}
