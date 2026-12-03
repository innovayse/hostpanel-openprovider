using System.Text.Json;
using System.Text.Json.Nodes;
using Hostpanel.Plugins.Openprovider.Json;
using Hostpanel.Sdk.Plugins.Enums;
using Hostpanel.Sdk.Plugins.Registrar;

namespace Hostpanel.Plugins.Openprovider.Dns;

/// <summary>
/// Converts between the host's <see cref="RegistrarDnsRecord"/> and the vendor's zone record (<c>recordRecordInfo</c> on
/// read, <c>zoneRecord</c> on write). The host names a record relative to the zone with <c>@</c> for the zone itself;
/// the vendor's write form takes the relative name with an empty name for the zone, and its read form may answer the
/// full name, so both are normalized here (see the README, "Unverified").
/// </summary>
internal static class DnsRecordMapper
{
    /// <summary>The host's name of the zone apex.</summary>
    private const string Apex = "@";

    /// <summary>The longest record value accepted.</summary>
    private const int MaxValueLength = 4096;

    /// <summary>The longest host name accepted.</summary>
    private const int MaxHostLength = 253;

    /// <summary>The largest time to live accepted, one week.</summary>
    private const int MaxTtl = 604800;

    /// <summary>Checks that a record can be sent.</summary>
    /// <param name="record">The record.</param>
    /// <returns><see langword="true"/> when it can be sent.</returns>
    internal static bool IsValid(RegistrarDnsRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (TypeName(record.Type) is null
            || string.IsNullOrWhiteSpace(record.Host)
            || record.Host.Length > MaxHostLength
            || record.Host.Any(char.IsWhiteSpace)
            || string.IsNullOrWhiteSpace(record.Value)
            || record.Value.Length > MaxValueLength
            || record.Value.Any(char.IsControl)
            || record.Ttl is < 0 or > MaxTtl)
        {
            return false;
        }

        var needsPriority = record.Type is RegistrarDnsRecordType.Mx or RegistrarDnsRecordType.Srv;
        return needsPriority ? record.Priority is >= 0 and <= ushort.MaxValue : true;
    }

    /// <summary>Builds the vendor's write form of a record.</summary>
    /// <param name="record">A record that passed <see cref="IsValid"/>.</param>
    /// <param name="zone">The zone name, such as <c>example.com</c>.</param>
    /// <returns>The JSON record.</returns>
    internal static JsonObject ToZoneRecord(RegistrarDnsRecord record, string zone)
    {
        var host = Relative(record.Host, zone);
        var item = new JsonObject
        {
            ["name"] = host == Apex ? string.Empty : host,
            ["type"] = TypeName(record.Type),
            ["value"] = record.Value,
            ["ttl"] = record.Ttl,
        };

        if (record.Type is RegistrarDnsRecordType.Mx or RegistrarDnsRecordType.Srv && record.Priority is not null)
        {
            item["prio"] = record.Priority.Value;
        }

        return item;
    }

    /// <summary>Reads a vendor record.</summary>
    /// <param name="item">The record object.</param>
    /// <param name="zone">The zone name.</param>
    /// <returns>The record, or <see langword="null"/> for a type the host does not manage (such as SOA).</returns>
    internal static RegistrarDnsRecord? Read(JsonElement item, string zone)
    {
        var type = ParseType(JsonReading.String(item, "type"));
        var value = JsonReading.String(item, "value");
        if (type is null || value is null)
        {
            return null;
        }

        var priority = type is RegistrarDnsRecordType.Mx or RegistrarDnsRecordType.Srv
            ? (int?)JsonReading.Long(item, "prio")
            : null;

        return new RegistrarDnsRecord(
            null,
            type.Value,
            Relative(JsonReading.String(item, "name") ?? string.Empty, zone),
            value,
            (int)(JsonReading.Long(item, "ttl") ?? 0),
            priority);
    }

    /// <summary>Tells whether two records are the same record: type, host, value and priority.</summary>
    /// <param name="left">One record.</param>
    /// <param name="right">The other record.</param>
    /// <param name="zone">The zone name, to compare host names in one form.</param>
    /// <returns><see langword="true"/> when they are the same record.</returns>
    internal static bool SameRecord(RegistrarDnsRecord left, RegistrarDnsRecord right, string zone)
    {
        return left.Type == right.Type
            && string.Equals(Relative(left.Host, zone), Relative(right.Host, zone), StringComparison.OrdinalIgnoreCase)
            && string.Equals(NormalizeValue(left), NormalizeValue(right), StringComparison.Ordinal)
            && (left.Type is not (RegistrarDnsRecordType.Mx or RegistrarDnsRecordType.Srv) || left.Priority == right.Priority);
    }

    /// <summary>Tells whether two records are the same record with the same time to live.</summary>
    /// <param name="left">One record.</param>
    /// <param name="right">The other record.</param>
    /// <param name="zone">The zone name.</param>
    /// <returns><see langword="true"/> when nothing would change.</returns>
    internal static bool SameContent(RegistrarDnsRecord left, RegistrarDnsRecord right, string zone)
    {
        return SameRecord(left, right, zone) && left.Ttl == right.Ttl;
    }

    /// <summary>Writes a host name relative to the zone, with <c>@</c> for the zone itself.</summary>
    /// <param name="host">The host name in any form.</param>
    /// <param name="zone">The zone name.</param>
    /// <returns>The relative name.</returns>
    private static string Relative(string host, string zone)
    {
        var name = host.Trim().TrimEnd('.').ToLowerInvariant();
        if (name.Length == 0 || name == Apex || name == zone)
        {
            return Apex;
        }

        var suffix = "." + zone;
        return name.EndsWith(suffix, StringComparison.Ordinal) ? name[..^suffix.Length] : name;
    }

    /// <summary>Normalizes a value for comparison: names compare without a trailing dot or case, text as it is.</summary>
    /// <param name="record">The record.</param>
    /// <returns>The value to compare.</returns>
    private static string NormalizeValue(RegistrarDnsRecord record)
    {
        return record.Type is RegistrarDnsRecordType.Cname or RegistrarDnsRecordType.Mx or RegistrarDnsRecordType.Ns
            ? record.Value.Trim().TrimEnd('.').ToLowerInvariant()
            : record.Value.Trim();
    }

    /// <summary>Names a record type the way the vendor writes it.</summary>
    /// <param name="type">The host's type.</param>
    /// <returns>The vendor's name, or <see langword="null"/> for a type it does not take.</returns>
    private static string? TypeName(RegistrarDnsRecordType type)
    {
        return type switch
        {
            RegistrarDnsRecordType.A => "A",
            RegistrarDnsRecordType.Aaaa => "AAAA",
            RegistrarDnsRecordType.Cname => "CNAME",
            RegistrarDnsRecordType.Mx => "MX",
            RegistrarDnsRecordType.Txt => "TXT",
            RegistrarDnsRecordType.Ns => "NS",
            RegistrarDnsRecordType.Srv => "SRV",
            RegistrarDnsRecordType.Caa => "CAA",
            _ => null,
        };
    }

    /// <summary>Reads the vendor's name of a record type.</summary>
    /// <param name="name">The vendor's name.</param>
    /// <returns>The host's type, or <see langword="null"/> for one it does not manage.</returns>
    private static RegistrarDnsRecordType? ParseType(string? name)
    {
        return name?.Trim().ToUpperInvariant() switch
        {
            "A" => RegistrarDnsRecordType.A,
            "AAAA" => RegistrarDnsRecordType.Aaaa,
            "CNAME" => RegistrarDnsRecordType.Cname,
            "MX" => RegistrarDnsRecordType.Mx,
            "TXT" => RegistrarDnsRecordType.Txt,
            "NS" => RegistrarDnsRecordType.Ns,
            "SRV" => RegistrarDnsRecordType.Srv,
            "CAA" => RegistrarDnsRecordType.Caa,
            _ => null,
        };
    }
}
