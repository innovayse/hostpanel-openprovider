using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Hostpanel.Plugins.Openprovider.Api;
using Hostpanel.Plugins.Openprovider.Contacts;
using Hostpanel.Plugins.Openprovider.Dns;
using Hostpanel.Plugins.Openprovider.Domains;
using Hostpanel.Plugins.Openprovider.Json;
using Hostpanel.Plugins.Openprovider.Pricing;
using Hostpanel.Sdk.Plugins.Enums;
using Hostpanel.Sdk.Plugins.Http;
using Hostpanel.Sdk.Plugins.Provisioning;
using Hostpanel.Sdk.Plugins.Registrar;
using Hostpanel.Sdk.Plugins.Results;
using Microsoft.Extensions.Logging;

namespace Hostpanel.Plugins.Openprovider;

/// <summary>
/// The Openprovider registrar plugin. Every call carries the account in its <see cref="RegistrarConnection"/>; the only
/// state kept between calls is the bearer token in memory. Orders look the domain up before they buy, so a retry after a
/// timeout never buys twice. A vendor refusal is a result, an unknown outcome is an exception the host retries, and no
/// result, exception or log line carries a credential, a token, a contact detail or the vendor's own text.
/// </summary>
public sealed class OpenproviderRegistrarPlugin : IRegistrarWhoisPlugin
{
    /// <summary>The fewest years of an order.</summary>
    private const int MinYears = 1;

    /// <summary>The most years of an order; registries allow at most ten.</summary>
    private const int MaxYears = 10;

    /// <summary>The fewest nameservers of a delegation.</summary>
    private const int MinNameservers = 1;

    /// <summary>The most nameservers of a delegation.</summary>
    private const int MaxNameservers = 13;

    /// <summary>The longest authorization code accepted.</summary>
    private const int MaxEppCodeLength = 255;

    /// <summary>The page size of the extension listing.</summary>
    private const int TldPageSize = 100;

    /// <summary>The most extension pages read.</summary>
    private const int MaxTldPages = 50;

    /// <summary>The registrar name a WHOIS answer shows.</summary>
    private const string RegistrarName = "Openprovider";

    /// <summary>The check status of a free domain.</summary>
    private const string FreeStatus = "free";

    /// <summary>The check status of a registered domain.</summary>
    private const string ActiveStatus = "active";

    /// <summary>The autorenew value that turns it on.</summary>
    private const string AutoRenewOn = "on";

    /// <summary>The autorenew value that turns it off.</summary>
    private const string AutoRenewOff = "off";

    /// <summary>The period unit of an order: years.</summary>
    private const string YearUnit = "y";

    /// <summary>The API client, used directly for the login of the connection test.</summary>
    private readonly OpenproviderApi _api;

    /// <summary>The shared account calls.</summary>
    private readonly OpenproviderAccount _account;

    /// <summary>The host's logger; it receives operation names and vendor codes only.</summary>
    private readonly ILogger<OpenproviderRegistrarPlugin> _logger;

    /// <summary>Initializes the plugin the way the host builds it.</summary>
    /// <param name="transport">The host's transport, the only way to reach the vendor.</param>
    /// <param name="logger">The host's logger.</param>
    public OpenproviderRegistrarPlugin(IPanelTransport transport, ILogger<OpenproviderRegistrarPlugin> logger)
        : this(transport, logger, TimeProvider.System, OpenproviderTimeouts.Default)
    {
    }

    /// <summary>Initializes the plugin with a clock and deadlines of the caller's choice, for tests.</summary>
    /// <param name="transport">The transport.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="timeouts">The deadlines of a call.</param>
    internal OpenproviderRegistrarPlugin(
        IPanelTransport transport,
        ILogger<OpenproviderRegistrarPlugin> logger,
        TimeProvider timeProvider,
        OpenproviderTimeouts timeouts)
    {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(logger);

        _api = new OpenproviderApi(transport, timeProvider, new OpenproviderTokenCache(), timeouts);
        _account = new OpenproviderAccount(_api);
        _logger = logger;
    }

    /// <inheritdoc />
    public Task<ValueResult<RegistrarAvailability, RegistrarRefusalReason>> CheckAvailabilityAsync(
        RegistrarAvailabilityContext context,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);

        return RunAsync(context.Connection, async credentials =>
        {
            var name = DomainName.Parse(context.DomainName);
            if (name is null)
            {
                return Done(new RegistrarAvailability(false) { Reason = RegistrarAvailabilityReason.InvalidName });
            }

            var body = new JsonObject
            {
                ["domains"] = new JsonArray(new JsonObject { ["name"] = name.Name, ["extension"] = name.Extension }),
                ["with_price"] = true,
            };

            var reply = await _api.SendAsync(credentials, HttpMethod.Post, "domains/check", body, ct);
            if (!reply.IsSuccess)
            {
                if (RefusalMapper.ToReason(reply.Code) == RegistrarRefusalReason.TldNotSupported)
                {
                    return Done(new RegistrarAvailability(false) { Reason = RegistrarAvailabilityReason.TldNotSupported });
                }

                return Refuse<RegistrarAvailability>(nameof(CheckAvailabilityAsync), reply.Code);
            }

            var result = JsonReading.Array(reply.Data, "results").FirstOrDefault();
            var status = JsonReading.String(result, "status");
            if (string.IsNullOrWhiteSpace(status))
            {
                throw new OpenproviderUnavailableException();
            }

            if (!string.Equals(status, FreeStatus, StringComparison.OrdinalIgnoreCase))
            {
                var reason = string.Equals(status, ActiveStatus, StringComparison.OrdinalIgnoreCase)
                    ? RegistrarAvailabilityReason.Registered
                    : RegistrarAvailabilityReason.Other;
                return Done(new RegistrarAvailability(false) { Reason = reason });
            }

            if (JsonReading.Bool(result, "is_premium") != true)
            {
                return Done(new RegistrarAvailability(true));
            }

            return Done(new RegistrarAvailability(true)
            {
                Reason = RegistrarAvailabilityReason.Premium,
                PremiumPrice = ReadPremiumPrice(result),
            });
        });
    }

    /// <inheritdoc />
    public Task<ValueResult<RegistrarOrder, RegistrarRefusalReason>> RegisterAsync(RegistrarRegisterContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);

        return RunAsync(context.Connection, async credentials =>
        {
            var name = DomainName.Parse(context.DomainName);
            if (name is null)
            {
                return Refused<RegistrarOrder>(RegistrarRefusalReason.Other);
            }

            if (context.Years is < MinYears or > MaxYears)
            {
                return Refused<RegistrarOrder>(RegistrarRefusalReason.Other);
            }

            if (context.Nameservers.Count > MaxNameservers || !context.Nameservers.All(DomainName.IsHostName))
            {
                return Refused<RegistrarOrder>(RegistrarRefusalReason.NameserverInvalid);
            }

            var roles = RoleContactsOf(context.Contact, context.RoleContacts);
            if (!roles.All(ContactMapper.IsValid))
            {
                return Refused<RegistrarOrder>(RegistrarRefusalReason.ContactInvalid);
            }

            // The vendor has no idempotency key: look the domain up first, so a retry after a timeout finds the first order.
            var existing = await _account.FindByNameAsync(credentials, name, ct);
            if (existing.IsRefused)
            {
                return Refuse<RegistrarOrder>(nameof(RegisterAsync), existing.RefusalCode);
            }

            if (existing.Domain is not null)
            {
                return ExistingOrder(existing.Domain);
            }

            var handles = await CreateHandlesAsync(credentials, roles, ct);
            if (handles.RefusalCode != 0 || handles.Handles is null)
            {
                return Refuse<RegistrarOrder>(nameof(RegisterAsync), handles.RefusalCode);
            }

            var body = OrderBody(name, handles.Handles, context.WhoisPrivacy);
            body["period"] = context.Years;
            body["unit"] = YearUnit;
            body["autorenew"] = context.AutoRenew ? AutoRenewOn : AutoRenewOff;
            if (context.Nameservers.Count > 0)
            {
                body["name_servers"] = NameserverArray(context.Nameservers);
            }

            AddExtendedAttributes(body, context.ExtendedAttributes);

            var reply = await _api.SendAsync(credentials, HttpMethod.Post, "domains", body, ct);
            return await AnswerOrderAsync(credentials, name, reply, nameof(RegisterAsync), ct);
        });
    }

    /// <inheritdoc />
    public Task<ValueResult<RegistrarOrder, RegistrarRefusalReason>> TransferAsync(RegistrarTransferContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);

        return RunAsync(context.Connection, async credentials =>
        {
            var name = DomainName.Parse(context.DomainName);
            if (name is null)
            {
                return Refused<RegistrarOrder>(RegistrarRefusalReason.Other);
            }

            if (string.IsNullOrWhiteSpace(context.EppCode) || context.EppCode.Length > MaxEppCodeLength)
            {
                return Refused<RegistrarOrder>(RegistrarRefusalReason.EppCodeInvalid);
            }

            if (context.Years is < MinYears or > MaxYears)
            {
                return Refused<RegistrarOrder>(RegistrarRefusalReason.Other);
            }

            var roles = RoleContactsOf(context.Contact, context.RoleContacts);
            if (!roles.All(ContactMapper.IsValid))
            {
                return Refused<RegistrarOrder>(RegistrarRefusalReason.ContactInvalid);
            }

            var existing = await _account.FindByNameAsync(credentials, name, ct);
            if (existing.IsRefused)
            {
                return Refuse<RegistrarOrder>(nameof(TransferAsync), existing.RefusalCode);
            }

            if (existing.Domain is not null)
            {
                return ExistingOrder(existing.Domain);
            }

            var handles = await CreateHandlesAsync(credentials, roles, ct);
            if (handles.RefusalCode != 0 || handles.Handles is null)
            {
                return Refuse<RegistrarOrder>(nameof(TransferAsync), handles.RefusalCode);
            }

            var body = OrderBody(name, handles.Handles, context.WhoisPrivacy);
            body["auth_code"] = context.EppCode;
            body["import_nameservers_from_registry"] = true;

            // TransferDomainRequest documents period, unit and autorenew. The years the transfer adds come from the host.
            // The SDK's transfer context carries no auto renewal choice, so autorenew is left out and the vendor applies
            // its documented default ("default": the reseller's account setting) rather than a value the host never chose.
            body["period"] = context.Years;
            body["unit"] = YearUnit;
            AddExtendedAttributes(body, context.ExtendedAttributes);

            var reply = await _api.SendAsync(credentials, HttpMethod.Post, "domains/transfer", body, ct);
            return await AnswerOrderAsync(credentials, name, reply, nameof(TransferAsync), ct);
        });
    }

    /// <inheritdoc />
    public Task<ValueResult<RegistrarOrder, RegistrarRefusalReason>> RenewAsync(RegistrarRenewContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);

        return RunAsync(context.Connection, async credentials =>
        {
            if (context.Years is < MinYears or > MaxYears)
            {
                return Refused<RegistrarOrder>(RegistrarRefusalReason.Other);
            }

            var lookup = await _account.GetAsync(credentials, context.Domain, ct);
            if (lookup.IsRefused)
            {
                return Refuse<RegistrarOrder>(nameof(RenewAsync), lookup.RefusalCode);
            }

            if (lookup.Domain is null)
            {
                return ValueResult<RegistrarOrder, RegistrarRefusalReason>.NotFound();
            }

            var domain = lookup.Domain;
            if (context.CurrentExpiresAt is { } current
                && domain.ExpiresAt is { } expires
                && expires.UtcDateTime.Date >= current.AddYears(context.Years).UtcDateTime.Date)
            {
                return ValueResult<RegistrarOrder, RegistrarRefusalReason>.AlreadyDone(new RegistrarOrder(domain.RegistrarRef, expires, false));
            }

            var name = DomainName.Parse(domain.FullName) ?? throw new OpenproviderUnavailableException();
            var body = new JsonObject
            {
                ["id"] = domain.Id,
                ["domain"] = new JsonObject { ["name"] = name.Name, ["extension"] = name.Extension },
                ["period"] = context.Years,
            };

            var reply = await _api.SendAsync(credentials, HttpMethod.Post, "domains/" + domain.RegistrarRef + "/renew", body, ct);
            if (!reply.IsSuccess)
            {
                return Refuse<RegistrarOrder>(nameof(RenewAsync), reply.Code);
            }

            // The renewal answer carries only a status; the host extends the expiry it holds.
            return Done(new RegistrarOrder(domain.RegistrarRef, null, false));
        });
    }

    /// <inheritdoc />
    public Task<ValueResult<RegistrarOrder, RegistrarRefusalReason>> CheckDomainActiveAsync(RegistrarDomainContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);

        return RunAsync(context.Connection, async credentials =>
        {
            var lookup = await _account.GetAsync(credentials, context.Domain, ct);
            if (lookup.IsRefused)
            {
                return Refuse<RegistrarOrder>(nameof(CheckDomainActiveAsync), lookup.RefusalCode);
            }

            if (lookup.Domain is null)
            {
                return ValueResult<RegistrarOrder, RegistrarRefusalReason>.NotFound();
            }

            return OpenproviderDomainStatus.IsDead(lookup.Domain.Status)
                ? Refused<RegistrarOrder>(RegistrarRefusalReason.Other)
                : Done(lookup.Domain.ToOrder());
        });
    }

    /// <inheritdoc />
    /// <remarks>The reference documents no endpoint that cancels a pending transfer, so this is not supported.</remarks>
    public Task<OperationResult<RegistrarRefusalReason>> CancelTransferAsync(RegistrarDomainContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Task.FromResult(OperationResult<RegistrarRefusalReason>.NotSupported());
    }

    /// <inheritdoc />
    /// <remarks>The reference documents no endpoint that prepares an outgoing transfer, so this is not supported.</remarks>
    public Task<OperationResult<RegistrarRefusalReason>> InitiateOutgoingTransferAsync(RegistrarDomainContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Task.FromResult(OperationResult<RegistrarRefusalReason>.NotSupported());
    }

    /// <inheritdoc />
    public Task<ValueResult<RegistrarEppCode, RegistrarRefusalReason>> GetEppCodeAsync(RegistrarDomainContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);

        return RunAsync(context.Connection, async credentials =>
        {
            var lookup = await _account.GetAsync(credentials, context.Domain, ct);
            if (lookup.IsRefused)
            {
                return Refuse<RegistrarEppCode>(nameof(GetEppCodeAsync), lookup.RefusalCode);
            }

            if (lookup.Domain is null)
            {
                return ValueResult<RegistrarEppCode, RegistrarRefusalReason>.NotFound();
            }

            var reply = await _api.GetAsync(credentials, "domains/" + lookup.Domain.RegistrarRef + "/authcode", ct);
            if (!reply.IsSuccess)
            {
                return Refuse<RegistrarEppCode>(nameof(GetEppCodeAsync), reply.Code);
            }

            var code = JsonReading.String(reply.Data, "auth_code");
            return string.IsNullOrWhiteSpace(code)
                ? Refused<RegistrarEppCode>(RegistrarRefusalReason.Other)
                : Done(new RegistrarEppCode(code));
        });
    }

    /// <inheritdoc />
    public Task<OperationResult<RegistrarRefusalReason>> SetNameserversAsync(RegistrarNameserversContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);

        return RunAsync(context.Connection, async credentials =>
        {
            var wanted = context.Nameservers
                .Select(host => (host ?? string.Empty).Trim().TrimEnd('.').ToLowerInvariant())
                .ToList();
            if (wanted.Count is < MinNameservers or > MaxNameservers
                || !wanted.All(DomainName.IsHostName)
                || wanted.Distinct(StringComparer.Ordinal).Count() != wanted.Count)
            {
                return OperationResult<RegistrarRefusalReason>.Refused(RegistrarRefusalReason.NameserverInvalid);
            }

            return await ChangeDomainAsync(
                credentials,
                context.Domain,
                nameof(SetNameserversAsync),
                domain => domain.Nameservers.Order(StringComparer.Ordinal).SequenceEqual(wanted.Order(StringComparer.Ordinal)),
                () => new JsonObject { ["name_servers"] = NameserverArray(wanted) },
                _ => true,
                ct);
        });
    }

    /// <inheritdoc />
    public Task<OperationResult<RegistrarRefusalReason>> SetAutoRenewAsync(RegistrarFlagContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);

        var wanted = context.Enabled ? AutoRenewOn : AutoRenewOff;
        return RunAsync(context.Connection, credentials => ChangeDomainAsync(
            credentials,
            context.Domain,
            nameof(SetAutoRenewAsync),
            domain => string.Equals(domain.AutoRenew, wanted, StringComparison.OrdinalIgnoreCase),
            () => new JsonObject { ["autorenew"] = wanted },
            _ => true,
            ct));
    }

    /// <inheritdoc />
    public Task<OperationResult<RegistrarRefusalReason>> SetWhoisPrivacyAsync(RegistrarFlagContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);

        return RunAsync(context.Connection, credentials => ChangeDomainAsync(
            credentials,
            context.Domain,
            nameof(SetWhoisPrivacyAsync),
            domain => domain.IsPrivacyEnabled == context.Enabled,
            () => new JsonObject { ["is_private_whois_enabled"] = context.Enabled },
            domain => !context.Enabled || domain.IsPrivacyAllowed,
            ct));
    }

    /// <inheritdoc />
    public Task<OperationResult<RegistrarRefusalReason>> SetRegistrarLockAsync(RegistrarFlagContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);

        return RunAsync(context.Connection, credentials => ChangeDomainAsync(
            credentials,
            context.Domain,
            nameof(SetRegistrarLockAsync),
            domain => domain.IsLocked == context.Enabled,
            () => new JsonObject { ["is_locked"] = context.Enabled },
            domain => domain.IsLockable,
            ct));
    }

    /// <inheritdoc />
    public Task<ValueResult<RegistrarContact, RegistrarRefusalReason>> GetContactAsync(RegistrarDomainContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);

        return RunAsync(context.Connection, async credentials =>
        {
            var lookup = await _account.GetAsync(credentials, context.Domain, ct);
            if (lookup.IsRefused)
            {
                return Refuse<RegistrarContact>(nameof(GetContactAsync), lookup.RefusalCode);
            }

            if (lookup.Domain is null)
            {
                return ValueResult<RegistrarContact, RegistrarRefusalReason>.NotFound();
            }

            if (string.IsNullOrWhiteSpace(lookup.Domain.OwnerHandle))
            {
                return Refused<RegistrarContact>(RegistrarRefusalReason.Other);
            }

            var owner = await _account.GetContactAsync(credentials, lookup.Domain.OwnerHandle, ct);
            return owner.Contact is null
                ? Refuse<RegistrarContact>(nameof(GetContactAsync), owner.RefusalCode)
                : Done<RegistrarContact>(owner.Contact);
        });
    }

    /// <inheritdoc />
    /// <remarks>
    /// Changes the registrant (owner handle). The vendor cannot rename a handle, and one handle can serve several domains,
    /// so the handle is changed in place only when the holder stays the same and no other domain uses it; otherwise the
    /// domain is pointed at a handle that already holds exactly this contact, or at a new one when none does, so a retried
    /// change does not leave a duplicate handle behind.
    /// </remarks>
    public Task<OperationResult<RegistrarRefusalReason>> SetContactAsync(RegistrarContactContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);

        return RunAsync(context.Connection, async credentials =>
        {
            if (!ContactMapper.IsValid(context.Contact))
            {
                return OperationResult<RegistrarRefusalReason>.Refused(RegistrarRefusalReason.ContactInvalid);
            }

            var lookup = await _account.GetAsync(credentials, context.Domain, ct);
            if (lookup.IsRefused)
            {
                return RefuseOperation(nameof(SetContactAsync), lookup.RefusalCode);
            }

            if (lookup.Domain is null)
            {
                return OperationResult<RegistrarRefusalReason>.NotFound();
            }

            var domain = lookup.Domain;
            var handle = domain.OwnerHandle;
            if (!string.IsNullOrWhiteSpace(handle))
            {
                var stored = await _account.GetContactAsync(credentials, handle, ct);
                if (stored.Contact is null)
                {
                    return RefuseOperation(nameof(SetContactAsync), stored.RefusalCode);
                }

                if (ContactMapper.SameContact(stored.Contact, context.Contact))
                {
                    return OperationResult<RegistrarRefusalReason>.AlreadyDone();
                }

                if (ContactMapper.SameHolder(stored.Contact, context.Contact)
                    && await _account.IsHandleExclusiveAsync(credentials, handle, ct))
                {
                    var update = await _account.UpdateHandleAsync(credentials, handle, context.Contact, ct);
                    return update.IsSuccess
                        ? OperationResult<RegistrarRefusalReason>.Done()
                        : RefuseOperation(nameof(SetContactAsync), update.Code);
                }
            }

            var target = await _account.FindOrCreateHandleAsync(credentials, context.Contact, ct);
            if (target.Handle is null)
            {
                return RefuseOperation(nameof(SetContactAsync), target.RefusalCode);
            }

            var reply = await _account.UpdateDomainAsync(credentials, domain, new JsonObject { ["owner_handle"] = target.Handle }, ct);
            return reply.IsSuccess
                ? OperationResult<RegistrarRefusalReason>.Done()
                : RefuseOperation(nameof(SetContactAsync), reply.Code);
        });
    }

    /// <inheritdoc />
    public Task<ValueResult<IReadOnlyList<RegistrarDnsRecord>, RegistrarRefusalReason>> GetDnsRecordsAsync(
        RegistrarDomainContext context,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);

        return RunAsync(context.Connection, async credentials =>
        {
            var lookup = await _account.GetAsync(credentials, context.Domain, ct);
            if (lookup.IsRefused)
            {
                return Refuse<IReadOnlyList<RegistrarDnsRecord>>(nameof(GetDnsRecordsAsync), lookup.RefusalCode);
            }

            if (lookup.Domain is null)
            {
                return ValueResult<IReadOnlyList<RegistrarDnsRecord>, RegistrarRefusalReason>.NotFound();
            }

            var listed = await _account.ListRecordsAsync(credentials, lookup.Domain.FullName, ct);
            return listed.Records is null
                ? Refuse<IReadOnlyList<RegistrarDnsRecord>>(nameof(GetDnsRecordsAsync), listed.RefusalCode)
                : Done<IReadOnlyList<RegistrarDnsRecord>>(listed.Records);
        });
    }

    /// <inheritdoc />
    public Task<OperationResult<RegistrarRefusalReason>> AddDnsRecordAsync(RegistrarDnsRecordContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);

        return RunAsync(context.Connection, credentials => ChangeZoneAsync(
            credentials,
            context.Domain,
            [context.Record],
            nameof(AddDnsRecordAsync),
            (zone, records) =>
            {
                if (records.Any(record => DnsRecordMapper.SameRecord(record, context.Record, zone.FullName)))
                {
                    return null;
                }

                return new JsonObject { ["add"] = new JsonArray(DnsRecordMapper.ToZoneRecord(context.Record, zone.FullName)) };
            },
            missingIsDone: false,
            ct));
    }

    /// <inheritdoc />
    public Task<OperationResult<RegistrarRefusalReason>> UpdateDnsRecordAsync(RegistrarDnsRecordUpdateContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);

        return RunAsync(context.Connection, credentials => ChangeZoneAsync(
            credentials,
            context.Domain,
            [context.Current, context.Updated],
            nameof(UpdateDnsRecordAsync),
            (zone, records) =>
            {
                if (records.Any(record => DnsRecordMapper.SameContent(record, context.Updated, zone.FullName)))
                {
                    return null;
                }

                var original = records.FirstOrDefault(record => DnsRecordMapper.SameRecord(record, context.Current, zone.FullName));
                if (original is null)
                {
                    return new JsonObject();
                }

                var change = new JsonObject
                {
                    ["original_record"] = DnsRecordMapper.ToZoneRecord(original, zone.FullName),
                    ["record"] = DnsRecordMapper.ToZoneRecord(context.Updated, zone.FullName),
                };
                return new JsonObject { ["update"] = new JsonArray(change) };
            },
            missingIsDone: false,
            ct));
    }

    /// <inheritdoc />
    public Task<OperationResult<RegistrarRefusalReason>> DeleteDnsRecordAsync(RegistrarDnsRecordRemovalContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);

        return RunAsync(context.Connection, credentials => ChangeZoneAsync(
            credentials,
            context.Domain,
            [context.Record],
            nameof(DeleteDnsRecordAsync),
            (zone, records) =>
            {
                var found = records.FirstOrDefault(record => DnsRecordMapper.SameRecord(record, context.Record, zone.FullName));
                return found is null
                    ? new JsonObject()
                    : new JsonObject { ["remove"] = new JsonArray(DnsRecordMapper.ToZoneRecord(found, zone.FullName)) };
            },
            missingIsDone: true,
            ct));
    }

    /// <inheritdoc />
    public Task<ValueResult<IReadOnlyList<RegistrarTldPricing>, RegistrarRefusalReason>> GetTldPricingAsync(
        RegistrarPricingContext context,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);

        return RunAsync(context.Connection, async credentials =>
        {
            List<RegistrarTldPricing> prices = [];
            for (var page = 0; page < MaxTldPages; page++)
            {
                var offset = page * TldPageSize;
                var path = "tlds?with_price=true&is_active=true&limit=" + TldPageSize.ToString(CultureInfo.InvariantCulture)
                    + "&offset=" + offset.ToString(CultureInfo.InvariantCulture);
                var reply = await _api.GetAsync(credentials, path, ct);
                if (!reply.IsSuccess)
                {
                    return Refuse<IReadOnlyList<RegistrarTldPricing>>(nameof(GetTldPricingAsync), reply.Code);
                }

                var items = JsonReading.Array(reply.Data, "results").ToList();
                prices.AddRange(items.Select(TldPricingReader.Read).OfType<RegistrarTldPricing>());

                var total = JsonReading.Long(reply.Data, "total") ?? 0;
                if (items.Count < TldPageSize || offset + items.Count >= total)
                {
                    return Done<IReadOnlyList<RegistrarTldPricing>>(prices);
                }
            }

            throw new OpenproviderUnavailableException();
        });
    }

    /// <inheritdoc />
    /// <remarks>Answers the WHOIS data the account holds for a domain it manages; a domain of another account is not found.</remarks>
    public Task<ValueResult<RegistrarWhois, RegistrarRefusalReason>> GetWhoisAsync(RegistrarWhoisContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);

        return RunAsync(context.Connection, async credentials =>
        {
            var name = DomainName.Parse(context.DomainName);
            if (name is null)
            {
                return Refused<RegistrarWhois>(RegistrarRefusalReason.Other);
            }

            var lookup = await _account.FindByNameAsync(credentials, name, ct);
            if (lookup.IsRefused)
            {
                return Refuse<RegistrarWhois>(nameof(GetWhoisAsync), lookup.RefusalCode);
            }

            if (lookup.Domain is null)
            {
                return ValueResult<RegistrarWhois, RegistrarRefusalReason>.NotFound();
            }

            var domain = lookup.Domain;
            if (domain.CreatedAt is null || domain.ExpiresAt is null || string.IsNullOrWhiteSpace(domain.OwnerHandle))
            {
                return Refused<RegistrarWhois>(RegistrarRefusalReason.Other);
            }

            var owner = await _account.GetContactAsync(credentials, domain.OwnerHandle, ct);
            if (owner.Contact is null)
            {
                return Refuse<RegistrarWhois>(nameof(GetWhoisAsync), owner.RefusalCode);
            }

            var registrant = string.IsNullOrWhiteSpace(owner.Contact.Organization)
                ? (owner.Contact.FirstName + " " + owner.Contact.LastName).Trim()
                : owner.Contact.Organization;
            return Done(new RegistrarWhois(RegistrarName, registrant, domain.CreatedAt.Value, domain.ExpiresAt.Value));
        });
    }

    /// <inheritdoc />
    public async Task<PanelConnectionTestResult> TestConnectionAsync(RegistrarTestConnectionContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);

        var credentials = OpenproviderEndpoint.Resolve(context.Connection);
        if (credentials is null)
        {
            return PanelConnectionTestResult.Failed(PanelConnectionOutcome.NotConfigured);
        }

        try
        {
            // A fresh login, not a cached token: the test is about the saved credentials.
            await _api.LoginAsync(credentials, ct);
            return PanelConnectionTestResult.Connected(null, null);
        }
        catch (OpenproviderAuthenticationException)
        {
            return PanelConnectionTestResult.Failed(PanelConnectionOutcome.AuthenticationFailed);
        }
        catch (OpenproviderUnavailableException)
        {
            return PanelConnectionTestResult.Failed(PanelConnectionOutcome.Unreachable);
        }
        catch (PluginHttpException)
        {
            return PanelConnectionTestResult.Failed(PanelConnectionOutcome.Unreachable);
        }
    }

    /// <summary>
    /// Runs an operation that answers a value: refuses when the plugin is not configured, and turns refused credentials
    /// into <see cref="RegistrarRefusalReason.AccessDenied"/>. Any other exception means the outcome is unknown and goes
    /// to the host, which retries.
    /// </summary>
    /// <typeparam name="T">The value type.</typeparam>
    /// <param name="connection">The connection.</param>
    /// <param name="operation">The operation.</param>
    /// <returns>The result.</returns>
    private static async Task<ValueResult<T, RegistrarRefusalReason>> RunAsync<T>(
        RegistrarConnection connection,
        Func<OpenproviderCredentials, Task<ValueResult<T, RegistrarRefusalReason>>> operation)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(connection);

        var credentials = OpenproviderEndpoint.Resolve(connection);
        if (credentials is null)
        {
            return Refused<T>(RegistrarRefusalReason.AccessDenied);
        }

        try
        {
            return await operation(credentials);
        }
        catch (OpenproviderAuthenticationException)
        {
            return Refused<T>(RegistrarRefusalReason.AccessDenied);
        }
    }

    /// <summary>Runs an operation that answers no value, the same way as the value form.</summary>
    /// <param name="connection">The connection.</param>
    /// <param name="operation">The operation.</param>
    /// <returns>The result.</returns>
    private static async Task<OperationResult<RegistrarRefusalReason>> RunAsync(
        RegistrarConnection connection,
        Func<OpenproviderCredentials, Task<OperationResult<RegistrarRefusalReason>>> operation)
    {
        ArgumentNullException.ThrowIfNull(connection);

        var credentials = OpenproviderEndpoint.Resolve(connection);
        if (credentials is null)
        {
            return OperationResult<RegistrarRefusalReason>.Refused(RegistrarRefusalReason.AccessDenied);
        }

        try
        {
            return await operation(credentials);
        }
        catch (OpenproviderAuthenticationException)
        {
            return OperationResult<RegistrarRefusalReason>.Refused(RegistrarRefusalReason.AccessDenied);
        }
    }

    /// <summary>
    /// Changes members of a domain unless they already have the wanted state: reads the domain, answers
    /// <c>AlreadyApplied</c> when nothing would change, and sends the change otherwise.
    /// </summary>
    /// <param name="credentials">The account.</param>
    /// <param name="target">The host's domain.</param>
    /// <param name="operation">The operation name, for the log.</param>
    /// <param name="isApplied">Tells whether the domain already has the wanted state.</param>
    /// <param name="changes">Builds the members to send.</param>
    /// <param name="isSupported">Tells whether the extension supports the change.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The result.</returns>
    private async Task<OperationResult<RegistrarRefusalReason>> ChangeDomainAsync(
        OpenproviderCredentials credentials,
        RegistrarDomain target,
        string operation,
        Func<OpenproviderDomain, bool> isApplied,
        Func<JsonObject> changes,
        Func<OpenproviderDomain, bool> isSupported,
        CancellationToken ct)
    {
        var lookup = await _account.GetAsync(credentials, target, ct);
        if (lookup.IsRefused)
        {
            return RefuseOperation(operation, lookup.RefusalCode);
        }

        if (lookup.Domain is null)
        {
            return OperationResult<RegistrarRefusalReason>.NotFound();
        }

        if (isApplied(lookup.Domain))
        {
            return OperationResult<RegistrarRefusalReason>.AlreadyDone();
        }

        if (!isSupported(lookup.Domain))
        {
            return OperationResult<RegistrarRefusalReason>.NotSupported();
        }

        var reply = await _account.UpdateDomainAsync(credentials, lookup.Domain, changes(), ct);
        return reply.IsSuccess ? OperationResult<RegistrarRefusalReason>.Done() : RefuseOperation(operation, reply.Code);
    }

    /// <summary>
    /// Changes a DNS zone: validates the records, reads the domain and its records, and lets <paramref name="plan"/> decide.
    /// The plan answers <see langword="null"/> when the change is already there, an empty object when the record to change
    /// is not there, and otherwise the <c>records</c> member to send.
    /// </summary>
    /// <param name="credentials">The account.</param>
    /// <param name="target">The host's domain.</param>
    /// <param name="records">The records of the context, validated first.</param>
    /// <param name="operation">The operation name, for the log.</param>
    /// <param name="plan">Decides the change from the zone name and its current records.</param>
    /// <param name="missingIsDone">Whether a missing record means the change is already there (a delete) or not found.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The result.</returns>
    private async Task<OperationResult<RegistrarRefusalReason>> ChangeZoneAsync(
        OpenproviderCredentials credentials,
        RegistrarDomain target,
        IReadOnlyList<RegistrarDnsRecord> records,
        string operation,
        Func<DomainName, IReadOnlyList<RegistrarDnsRecord>, JsonObject?> plan,
        bool missingIsDone,
        CancellationToken ct)
    {
        if (!records.All(DnsRecordMapper.IsValid))
        {
            return OperationResult<RegistrarRefusalReason>.Refused(RegistrarRefusalReason.DnsRecordInvalid);
        }

        var lookup = await _account.GetAsync(credentials, target, ct);
        if (lookup.IsRefused)
        {
            return RefuseOperation(operation, lookup.RefusalCode);
        }

        var zone = lookup.Domain is null ? null : DomainName.Parse(lookup.Domain.FullName);
        if (zone is null)
        {
            return OperationResult<RegistrarRefusalReason>.NotFound();
        }

        var listed = await _account.ListRecordsAsync(credentials, zone.FullName, ct);
        if (listed.Records is null)
        {
            return RefuseOperation(operation, listed.RefusalCode);
        }

        var change = plan(zone, listed.Records);
        if (change is null)
        {
            return OperationResult<RegistrarRefusalReason>.AlreadyDone();
        }

        if (change.Count == 0)
        {
            return missingIsDone ? OperationResult<RegistrarRefusalReason>.AlreadyDone() : OperationResult<RegistrarRefusalReason>.NotFound();
        }

        var reply = await _account.UpdateZoneAsync(credentials, zone, change, ct);
        return reply.IsSuccess ? OperationResult<RegistrarRefusalReason>.Done() : RefuseOperation(operation, reply.Code);
    }

    /// <summary>
    /// Answers the vendor's reply to a registration or a transfer. A refusal because the domain already exists is checked
    /// against the account once more, so a second order that raced the first finds it instead of failing.
    /// </summary>
    /// <param name="credentials">The account.</param>
    /// <param name="name">The domain name.</param>
    /// <param name="reply">The vendor's reply.</param>
    /// <param name="operation">The operation name, for the log.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The result.</returns>
    private async Task<ValueResult<RegistrarOrder, RegistrarRefusalReason>> AnswerOrderAsync(
        OpenproviderCredentials credentials,
        DomainName name,
        OpenproviderReply reply,
        string operation,
        CancellationToken ct)
    {
        if (!reply.IsSuccess)
        {
            if (OpenproviderErrorCodes.IsDomainTaken(reply.Code))
            {
                var again = await _account.FindByNameAsync(credentials, name, ct);
                if (again.Domain is not null)
                {
                    return ExistingOrder(again.Domain);
                }
            }

            return Refuse<RegistrarOrder>(operation, reply.Code);
        }

        var id = JsonReading.Long(reply.Data, "id");
        if (id is null or <= 0)
        {
            // The vendor accepted something but did not say what: the host must not record a purchase it cannot address.
            throw new OpenproviderUnavailableException();
        }

        var active = OpenproviderDomainStatus.IsActive(JsonReading.String(reply.Data, "status"));
        var order = new RegistrarOrder(
            id.Value.ToString(CultureInfo.InvariantCulture),
            active ? JsonReading.Date(reply.Data, "expiration_date") : null,
            !active);
        return Done(order);
    }

    /// <summary>Creates one customer handle per distinct contact of an order, in the order owner, admin, tech, billing.</summary>
    /// <param name="credentials">The account.</param>
    /// <param name="roles">The owner, admin, tech and billing contacts.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The four handles, or the vendor's refusal code.</returns>
    private async Task<(string[]? Handles, int RefusalCode)> CreateHandlesAsync(
        OpenproviderCredentials credentials,
        IReadOnlyList<RegistrarContact> roles,
        CancellationToken ct)
    {
        var created = new Dictionary<RegistrarContact, string>();
        var handles = new string[roles.Count];
        for (var index = 0; index < roles.Count; index++)
        {
            if (!created.TryGetValue(roles[index], out var handle))
            {
                var result = await _account.FindOrCreateHandleAsync(credentials, roles[index], ct);
                if (result.Handle is null)
                {
                    return (null, result.RefusalCode);
                }

                handle = result.Handle;
                created[roles[index]] = handle;
            }

            handles[index] = handle;
        }

        return (handles, 0);
    }

    /// <summary>Lists the owner, admin, tech and billing contacts of an order, each falling back to the registrant.</summary>
    /// <param name="registrant">The registrant.</param>
    /// <param name="roles">The role contacts.</param>
    /// <returns>The four contacts.</returns>
    private static IReadOnlyList<RegistrarContact> RoleContactsOf(RegistrarContact registrant, RegistrarRoleContacts roles)
    {
        ArgumentNullException.ThrowIfNull(registrant);
        ArgumentNullException.ThrowIfNull(roles);

        return [registrant, roles.AdminOr(registrant), roles.TechnicalOr(registrant), roles.BillingOr(registrant)];
    }

    /// <summary>Builds the members a registration and a transfer share.</summary>
    /// <param name="name">The domain name.</param>
    /// <param name="handles">The owner, admin, tech and billing handles.</param>
    /// <param name="whoisPrivacy">Whether WHOIS privacy is wanted.</param>
    /// <returns>The JSON body.</returns>
    private static JsonObject OrderBody(DomainName name, string[] handles, bool whoisPrivacy)
    {
        return new JsonObject
        {
            ["domain"] = new JsonObject { ["name"] = name.Name, ["extension"] = name.Extension },
            ["owner_handle"] = handles[0],
            ["admin_handle"] = handles[1],
            ["tech_handle"] = handles[2],
            ["billing_handle"] = handles[3],
            ["is_private_whois_enabled"] = whoisPrivacy,
        };
    }

    /// <summary>
    /// Adds the registry attributes the host collected as the vendor's <c>additional_data</c>. Keys are passed as they are
    /// named in the vendor's <c>domainAdditionalData</c>; a key that is not a plain snake case name is dropped.
    /// </summary>
    /// <param name="body">The order body.</param>
    /// <param name="attributes">The attributes.</param>
    private static void AddExtendedAttributes(JsonObject body, IReadOnlyDictionary<string, string> attributes)
    {
        var data = new JsonObject();
        foreach (var (key, value) in attributes)
        {
            if (key.Length is > 0 and <= 64 && key.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_'))
            {
                data[key] = value;
            }
        }

        if (data.Count > 0)
        {
            body["additional_data"] = data;
        }
    }

    /// <summary>Builds the vendor's nameserver list.</summary>
    /// <param name="hosts">The host names.</param>
    /// <returns>The JSON array with a sequence number per host.</returns>
    private static JsonArray NameserverArray(IReadOnlyList<string> hosts)
    {
        var array = new JsonArray();
        for (var index = 0; index < hosts.Count; index++)
        {
            array.Add(new JsonObject
            {
                ["name"] = hosts[index].Trim().TrimEnd('.').ToLowerInvariant(),
                ["seq_nr"] = index + 1,
            });
        }

        return array;
    }

    /// <summary>Reads the premium registration price of a check result.</summary>
    /// <param name="result">The <c>domainCheckDomainResult</c> object.</param>
    /// <returns>The price, or <see langword="null"/> when the vendor did not give one.</returns>
    private static RegistrarPremiumPrice? ReadPremiumPrice(JsonElement result)
    {
        var premium = JsonReading.Member(result, "premium");
        if (premium is null)
        {
            return null;
        }

        var currency = JsonReading.String(premium.Value, "currency");
        var price = JsonReading.Member(premium.Value, "price");
        var create = price is null ? null : JsonReading.Decimal(price.Value, "create");
        return string.IsNullOrWhiteSpace(currency) || create is null or <= 0
            ? null
            : new RegistrarPremiumPrice(currency.Trim().ToUpperInvariant(), create.Value, null);
    }

    /// <summary>Answers an order the account already holds.</summary>
    /// <param name="domain">The domain.</param>
    /// <returns><c>AlreadyApplied</c> with the order, or a refusal when the earlier order failed.</returns>
    private static ValueResult<RegistrarOrder, RegistrarRefusalReason> ExistingOrder(OpenproviderDomain domain)
    {
        return OpenproviderDomainStatus.IsDead(domain.Status)
            ? Refused<RegistrarOrder>(RegistrarRefusalReason.Other)
            : ValueResult<RegistrarOrder, RegistrarRefusalReason>.AlreadyDone(domain.ToOrder());
    }

    /// <summary>Answers a vendor refusal of a value operation, logging only the operation and the code.</summary>
    /// <typeparam name="T">The value type.</typeparam>
    /// <param name="operation">The operation name.</param>
    /// <param name="code">The vendor code.</param>
    /// <returns><c>NotFound</c> for a domain the account does not hold, otherwise the mapped refusal.</returns>
    private ValueResult<T, RegistrarRefusalReason> Refuse<T>(string operation, int code)
        where T : class
    {
        _logger.LogWarning("Openprovider refused {Operation} with code {Code}", operation, code);
        return OpenproviderErrorCodes.IsDomainNotFound(code)
            ? ValueResult<T, RegistrarRefusalReason>.NotFound()
            : Refused<T>(RefusalMapper.ToReason(code));
    }

    /// <summary>Answers a vendor refusal of an operation without a value, logging only the operation and the code.</summary>
    /// <param name="operation">The operation name.</param>
    /// <param name="code">The vendor code.</param>
    /// <returns><c>NotFound</c> for a domain the account does not hold, otherwise the mapped refusal.</returns>
    private OperationResult<RegistrarRefusalReason> RefuseOperation(string operation, int code)
    {
        _logger.LogWarning("Openprovider refused {Operation} with code {Code}", operation, code);
        return OpenproviderErrorCodes.IsDomainNotFound(code)
            ? OperationResult<RegistrarRefusalReason>.NotFound()
            : OperationResult<RegistrarRefusalReason>.Refused(RefusalMapper.ToReason(code));
    }

    /// <summary>Answers a success with a value.</summary>
    /// <typeparam name="T">The value type.</typeparam>
    /// <param name="value">The value.</param>
    /// <returns>The result.</returns>
    private static ValueResult<T, RegistrarRefusalReason> Done<T>(T value)
        where T : class
    {
        return ValueResult<T, RegistrarRefusalReason>.Done(value);
    }

    /// <summary>Answers a refusal of a value operation.</summary>
    /// <typeparam name="T">The value type.</typeparam>
    /// <param name="reason">The reason.</param>
    /// <returns>The result.</returns>
    private static ValueResult<T, RegistrarRefusalReason> Refused<T>(RegistrarRefusalReason reason)
        where T : class
    {
        return ValueResult<T, RegistrarRefusalReason>.Refused(reason);
    }
}
