using System.Globalization;
using System.Text.Json;

namespace Hostpanel.Plugins.Openprovider.Json;

/// <summary>
/// Tolerant readers of the vendor's JSON: a member that is missing, <c>null</c> or of another type reads as
/// <see langword="null"/>, so an answer that drifts from the documentation fails safe instead of throwing.
/// </summary>
internal static class JsonReading
{
    /// <summary>Reads a member of an object.</summary>
    /// <param name="element">The object.</param>
    /// <param name="name">The member name.</param>
    /// <returns>The member, or <see langword="null"/>.</returns>
    internal static JsonElement? Member(JsonElement element, string name)
    {
        if (element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(name, out var value)
            && value.ValueKind is not JsonValueKind.Null and not JsonValueKind.Undefined)
        {
            return value;
        }

        return null;
    }

    /// <summary>Reads a string member.</summary>
    /// <param name="element">The object.</param>
    /// <param name="name">The member name.</param>
    /// <returns>The text, or <see langword="null"/>.</returns>
    internal static string? String(JsonElement element, string name)
    {
        return Member(element, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;
    }

    /// <summary>Reads a whole number member, written as a number or as text.</summary>
    /// <param name="element">The object.</param>
    /// <param name="name">The member name.</param>
    /// <returns>The number, or <see langword="null"/>.</returns>
    internal static long? Long(JsonElement element, string name)
    {
        var value = Member(element, name);
        if (value is { ValueKind: JsonValueKind.Number } number && number.TryGetInt64(out var parsed))
        {
            return parsed;
        }

        if (value is { ValueKind: JsonValueKind.String } text
            && long.TryParse(text.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var fromText))
        {
            return fromText;
        }

        return null;
    }

    /// <summary>Reads a decimal number member.</summary>
    /// <param name="element">The object.</param>
    /// <param name="name">The member name.</param>
    /// <returns>The number, or <see langword="null"/>.</returns>
    internal static decimal? Decimal(JsonElement element, string name)
    {
        return Member(element, name) is { ValueKind: JsonValueKind.Number } value && value.TryGetDecimal(out var parsed)
            ? parsed
            : null;
    }

    /// <summary>Reads a boolean member.</summary>
    /// <param name="element">The object.</param>
    /// <param name="name">The member name.</param>
    /// <returns>The flag, or <see langword="null"/>.</returns>
    internal static bool? Bool(JsonElement element, string name)
    {
        return Member(element, name) switch
        {
            { ValueKind: JsonValueKind.True } => true,
            { ValueKind: JsonValueKind.False } => false,
            _ => null,
        };
    }

    /// <summary>
    /// Reads a date member. The vendor writes dates as <c>yyyy-MM-dd HH:mm:ss</c> without an offset; they are read as UTC
    /// (see the README: the time zone is not documented).
    /// </summary>
    /// <param name="element">The object.</param>
    /// <param name="name">The member name.</param>
    /// <returns>The moment, or <see langword="null"/>.</returns>
    internal static DateTimeOffset? Date(JsonElement element, string name)
    {
        var text = String(element, name);
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        return DateTimeOffset.TryParse(
            text,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var parsed)
            ? parsed
            : null;
    }

    /// <summary>Reads the items of an array member.</summary>
    /// <param name="element">The object.</param>
    /// <param name="name">The member name.</param>
    /// <returns>The items; empty when the member is not an array.</returns>
    internal static IEnumerable<JsonElement> Array(JsonElement element, string name)
    {
        return Member(element, name) is { ValueKind: JsonValueKind.Array } value
            ? value.EnumerateArray()
            : Enumerable.Empty<JsonElement>();
    }
}
