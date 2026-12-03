using System.Globalization;
using System.Text.RegularExpressions;

namespace Hostpanel.Plugins.Openprovider.Domains;

/// <summary>
/// A domain name checked and split the way the vendor wants it: <c>name</c> is the first label and <c>extension</c> the
/// rest (<c>example.co.uk</c> is <c>example</c> and <c>co.uk</c>). A unicode name is converted to punycode.
/// </summary>
/// <param name="Name">The first label, in lower case ASCII.</param>
/// <param name="Extension">The extension without a leading dot, in lower case ASCII.</param>
internal sealed partial record DomainName(string Name, string Extension)
{
    /// <summary>The longest domain name the DNS allows.</summary>
    private const int MaxLength = 253;

    /// <summary>Gets the full name, such as <c>example.com</c>.</summary>
    internal string FullName => Name + "." + Extension;

    /// <summary>Checks and splits a domain name.</summary>
    /// <param name="value">The name as the host sent it.</param>
    /// <returns>The split name, or <see langword="null"/> when it is not a valid domain name.</returns>
    internal static DomainName? Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string ascii;
        try
        {
            ascii = new IdnMapping().GetAscii(value.Trim().TrimEnd('.')).ToLowerInvariant();
        }
        catch (ArgumentException)
        {
            return null;
        }

        if (ascii.Length > MaxLength)
        {
            return null;
        }

        var labels = ascii.Split('.');
        if (labels.Length < 2 || !labels.All(label => LabelPattern().IsMatch(label)))
        {
            return null;
        }

        return new DomainName(labels[0], string.Join('.', labels.Skip(1)));
    }

    /// <summary>Tells whether a host name, such as a nameserver, is well formed.</summary>
    /// <param name="value">The host name.</param>
    /// <returns><see langword="true"/> when it is.</returns>
    internal static bool IsHostName(string? value)
    {
        return Parse(value) is not null;
    }

    /// <summary>One DNS label: letters, digits and inner hyphens, 1 to 63 characters.</summary>
    /// <returns>The pattern.</returns>
    [GeneratedRegex("^[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex LabelPattern();
}
