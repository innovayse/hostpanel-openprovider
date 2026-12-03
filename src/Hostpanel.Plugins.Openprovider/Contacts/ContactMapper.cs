using System.Net.Mail;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Hostpanel.Plugins.Openprovider.Json;
using Hostpanel.Sdk.Plugins.Registrar;

namespace Hostpanel.Plugins.Openprovider.Contacts;

/// <summary>
/// Converts between the host's <see cref="RegistrarContact"/> and the vendor's customer object
/// (<c>customerCreateCustomerRequest</c>, <c>customerUpdateCustomerRequest</c>, <c>customerGetCustomerResponseData</c>).
/// </summary>
internal static partial class ContactMapper
{
    /// <summary>The longest single contact field accepted.</summary>
    private const int MaxFieldLength = 255;

    /// <summary>Checks that a contact can be sent: names, a valid e-mail, an EPP phone and a two letter country.</summary>
    /// <param name="contact">The contact.</param>
    /// <returns><see langword="true"/> when it can be sent.</returns>
    internal static bool IsValid(RegistrarContact contact)
    {
        ArgumentNullException.ThrowIfNull(contact);

        string?[] required = [contact.FirstName, contact.LastName, contact.Email, contact.Address1, contact.City, contact.PostalCode];
        if (required.Any(string.IsNullOrWhiteSpace))
        {
            return false;
        }

        string?[] all = [.. required, contact.Organization, contact.Address2, contact.State, contact.Phone];
        if (all.Any(value => value is not null && value.Length > MaxFieldLength))
        {
            return false;
        }

        return MailAddress.TryCreate(contact.Email.Trim(), out _)
            && PhoneNumber.From(contact) is not null
            && CountryPattern().IsMatch(contact.Country ?? string.Empty);
    }

    /// <summary>Builds the body that creates a customer handle.</summary>
    /// <param name="contact">A contact that passed <see cref="IsValid"/>.</param>
    /// <returns>The JSON body.</returns>
    internal static JsonObject ToCreateRequest(RegistrarContact contact)
    {
        var body = ToUpdateRequest(contact);
        body["name"] = new JsonObject
        {
            ["first_name"] = contact.FirstName.Trim(),
            ["last_name"] = contact.LastName.Trim(),
        };

        if (!string.IsNullOrWhiteSpace(contact.Organization))
        {
            body["company_name"] = contact.Organization.Trim();
        }

        return body;
    }

    /// <summary>
    /// Builds the body that updates a customer handle. The vendor's update request has no name or company members, so a
    /// change of either needs a new handle.
    /// </summary>
    /// <param name="contact">A contact that passed <see cref="IsValid"/>.</param>
    /// <returns>The JSON body.</returns>
    internal static JsonObject ToUpdateRequest(RegistrarContact contact)
    {
        ArgumentNullException.ThrowIfNull(contact);

        var phone = PhoneNumber.From(contact)
            ?? throw new ArgumentException("The contact has no valid phone number.", nameof(contact));

        var street = string.IsNullOrWhiteSpace(contact.Address2)
            ? contact.Address1.Trim()
            : contact.Address1.Trim() + ", " + contact.Address2.Trim();

        return new JsonObject
        {
            ["email"] = contact.Email.Trim(),
            ["phone"] = new JsonObject
            {
                ["country_code"] = phone.CountryCode,
                ["area_code"] = string.Empty,
                ["subscriber_number"] = phone.Subscriber,
            },
            ["address"] = new JsonObject
            {
                ["street"] = street,
                ["number"] = string.Empty,
                ["city"] = contact.City.Trim(),
                ["state"] = contact.State?.Trim() ?? string.Empty,
                ["zipcode"] = contact.PostalCode.Trim(),
                ["country"] = contact.Country.Trim().ToUpperInvariant(),
            },
        };
    }

    /// <summary>Reads a customer object.</summary>
    /// <param name="data">The <c>data</c> of a customer answer.</param>
    /// <returns>The contact, or <see langword="null"/> when the object has no name.</returns>
    internal static RegistrarContact? Read(JsonElement data)
    {
        var name = JsonReading.Member(data, "name");
        var firstName = name is null ? null : JsonReading.String(name.Value, "first_name");
        var lastName = name is null ? null : JsonReading.String(name.Value, "last_name");
        if (string.IsNullOrWhiteSpace(firstName) && string.IsNullOrWhiteSpace(lastName))
        {
            return null;
        }

        var phone = JsonReading.Member(data, "phone");
        var address = JsonReading.Member(data, "address");
        var company = JsonReading.String(data, "company_name");

        return new RegistrarContact(
            firstName ?? string.Empty,
            lastName ?? string.Empty,
            string.IsNullOrWhiteSpace(company) ? null : company,
            JsonReading.String(data, "email") ?? string.Empty,
            phone is null
                ? string.Empty
                : PhoneNumber.Format(
                    JsonReading.String(phone.Value, "country_code"),
                    JsonReading.String(phone.Value, "area_code"),
                    JsonReading.String(phone.Value, "subscriber_number")),
            address is null ? string.Empty : JoinStreet(address.Value),
            null,
            address is null ? string.Empty : JsonReading.String(address.Value, "city") ?? string.Empty,
            address is null ? string.Empty : JsonReading.String(address.Value, "state") ?? string.Empty,
            address is null ? string.Empty : JsonReading.String(address.Value, "zipcode") ?? string.Empty,
            address is null ? string.Empty : (JsonReading.String(address.Value, "country") ?? string.Empty).ToUpperInvariant());
    }

    /// <summary>Tells whether two contacts name the same holder, which an update of a handle cannot change.</summary>
    /// <param name="left">One contact.</param>
    /// <param name="right">The other contact.</param>
    /// <returns><see langword="true"/> when first name, last name and organization agree.</returns>
    internal static bool SameHolder(RegistrarContact left, RegistrarContact right)
    {
        return Same(left.FirstName, right.FirstName)
            && Same(left.LastName, right.LastName)
            && Same(left.Organization, right.Organization);
    }

    /// <summary>Tells whether two contacts agree on every member the vendor stores, compared the way it stores them.</summary>
    /// <param name="stored">The contact read back from the vendor.</param>
    /// <param name="wanted">The contact the host sent.</param>
    /// <returns><see langword="true"/> when nothing would change.</returns>
    internal static bool SameContact(RegistrarContact stored, RegistrarContact wanted)
    {
        var wantedStreet = string.IsNullOrWhiteSpace(wanted.Address2)
            ? wanted.Address1
            : wanted.Address1.Trim() + ", " + wanted.Address2.Trim();
        var wantedPhone = PhoneNumber.From(wanted);

        return SameHolder(stored, wanted)
            && Same(stored.Email, wanted.Email)
            && wantedPhone is not null
            && Same(stored.Phone, wantedPhone.CountryCode + "." + wantedPhone.Subscriber)
            && Same(stored.Address1, wantedStreet)
            && Same(stored.City, wanted.City)
            && Same(stored.State, wanted.State)
            && Same(stored.PostalCode, wanted.PostalCode)
            && Same(stored.Country, wanted.Country);
    }

    /// <summary>Joins the vendor's street, number and suffix into one address line.</summary>
    /// <param name="address">The address object.</param>
    /// <returns>The address line.</returns>
    private static string JoinStreet(JsonElement address)
    {
        string?[] parts = [JsonReading.String(address, "street"), JsonReading.String(address, "number"), JsonReading.String(address, "suffix")];
        return string.Join(' ', parts.Where(part => !string.IsNullOrWhiteSpace(part)).Select(part => (part ?? string.Empty).Trim()));
    }

    /// <summary>Compares two texts without regard to case or surrounding space; empty and missing are equal.</summary>
    /// <param name="left">One text.</param>
    /// <param name="right">The other text.</param>
    /// <returns><see langword="true"/> when they agree.</returns>
    private static bool Same(string? left, string? right)
    {
        return string.Equals((left ?? string.Empty).Trim(), (right ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>An ISO 3166-1 alpha-2 country code.</summary>
    /// <returns>The pattern.</returns>
    [GeneratedRegex("^[A-Za-z]{2}$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex CountryPattern();
}
