using System.Globalization;
using System.Text.RegularExpressions;
using Hostpanel.Sdk.Plugins.Registrar;
using Hostpanel.Sdk.Plugins.Diagnostics;

namespace Hostpanel.Plugins.Openprovider.Contacts;

/// <summary>
/// A phone number in the vendor's parts. The host stores the EPP form <c>+CC.NNNN</c>; the country calling code cannot be
/// told apart from the rest of a number written without the dot, so such a number is refused rather than guessed. The
/// subscriber number prints as <c>***</c>.
/// </summary>
/// <param name="CountryCode">The country calling code with its plus sign, such as <c>+31</c>.</param>
/// <param name="Subscriber">The rest of the number, digits only. Personal data.</param>
internal sealed partial record PhoneNumber(string CountryCode, [property: SecretMember] string Subscriber)
{
    /// <summary>
    /// Reads the phone of a contact: the host's parsed <see cref="RegistrarContact.PhoneNumber"/> when it has one, otherwise
    /// the free text in the EPP form.
    /// </summary>
    /// <param name="contact">The contact.</param>
    /// <returns>The parts, or <see langword="null"/> when the contact has no usable number.</returns>
    internal static PhoneNumber? From(RegistrarContact contact)
    {
        ArgumentNullException.ThrowIfNull(contact);

        return contact.PhoneNumber is { } parsed
            ? new PhoneNumber("+" + parsed.CountryCallingCode.ToString(CultureInfo.InvariantCulture), parsed.NationalNumber)
            : Parse(contact.Phone);
    }

    /// <summary>Reads a phone number in the EPP form.</summary>
    /// <param name="value">The number as the host stores it.</param>
    /// <returns>The parts, or <see langword="null"/> when the number is not in the EPP form.</returns>
    internal static PhoneNumber? Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var compact = Separators().Replace(value, string.Empty);
        var match = EppPattern().Match(compact);
        if (!match.Success)
        {
            return null;
        }

        return new PhoneNumber("+" + match.Groups["cc"].Value, match.Groups["number"].Value);
    }

    /// <summary>Writes the number in the EPP form.</summary>
    /// <param name="countryCode">The country calling code, with or without its plus sign.</param>
    /// <param name="areaCode">The area code, or <see langword="null"/>.</param>
    /// <param name="subscriber">The subscriber number.</param>
    /// <returns>The number as <c>+CC.NNNN</c>, or an empty text when a part is missing.</returns>
    internal static string Format(string? countryCode, string? areaCode, string? subscriber)
    {
        var cc = Digits().Replace(countryCode ?? string.Empty, string.Empty);
        var rest = Digits().Replace((areaCode ?? string.Empty) + (subscriber ?? string.Empty), string.Empty);
        return cc.Length == 0 || rest.Length == 0 ? string.Empty : "+" + cc + "." + rest;
    }

    /// <summary>The EPP phone form: a plus, 1 to 3 digits, a dot and 4 to 14 digits.</summary>
    /// <returns>The pattern.</returns>
    [GeneratedRegex(@"^\+(?<cc>[1-9][0-9]{0,2})\.(?<number>[0-9]{4,14})$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex EppPattern();

    /// <summary>Spaces, hyphens and brackets people type inside a number.</summary>
    /// <returns>The pattern.</returns>
    [GeneratedRegex(@"[\s\-()]", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex Separators();

    /// <summary>Anything that is not a digit.</summary>
    /// <returns>The pattern.</returns>
    [GeneratedRegex("[^0-9]", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex Digits();
}
