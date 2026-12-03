using System.Text.Json;
using Hostpanel.Plugins.Openprovider.Json;
using Hostpanel.Sdk.Plugins.Registrar;

namespace Hostpanel.Plugins.Openprovider.Pricing;

/// <summary>
/// Reads the prices of one extension from the vendor's <c>tldTld</c> object (<c>GET /tlds?with_price=true</c>). The
/// reseller price is what the account pays. The reference does not say for how many years a price is quoted, so only the
/// one year period is answered, and only for an extension whose minimum period is one year (see the README).
/// </summary>
internal static class TldPricingReader
{
    /// <summary>The one period answered.</summary>
    private const int OneYear = 1;

    /// <summary>Reads one extension.</summary>
    /// <param name="tld">The <c>tldTld</c> object.</param>
    /// <returns>The prices, or <see langword="null"/> when the extension has no usable one year registration price.</returns>
    internal static RegistrarTldPricing? Read(JsonElement tld)
    {
        var name = JsonReading.String(tld, "name");
        var prices = JsonReading.Member(tld, "prices");
        if (string.IsNullOrWhiteSpace(name) || prices is null)
        {
            return null;
        }

        var minPeriod = JsonReading.Long(prices.Value, "min_period") ?? JsonReading.Long(tld, "min_period") ?? OneYear;
        if (minPeriod > OneYear)
        {
            return null;
        }

        var create = ResellerPrice(prices.Value, "create_price");
        if (create is null)
        {
            return null;
        }

        var currency = create.Value.Currency;
        return new RegistrarTldPricing(
            name.Trim().TrimStart('.').ToLowerInvariant(),
            currency,
            OneYearOf(create.Value.Amount),
            OneYearOf(SameCurrency(ResellerPrice(prices.Value, "transfer_price"), currency)),
            OneYearOf(SameCurrency(ResellerPrice(prices.Value, "renew_price"), currency)));
    }

    /// <summary>Reads the reseller price of one operation.</summary>
    /// <param name="prices">The <c>tldPrices</c> object.</param>
    /// <param name="member">The operation's member, such as <c>create_price</c>.</param>
    /// <returns>The currency and amount, or <see langword="null"/> when missing or not positive.</returns>
    private static (string Currency, decimal Amount)? ResellerPrice(JsonElement prices, string member)
    {
        var operation = JsonReading.Member(prices, member);
        var reseller = operation is null ? null : JsonReading.Member(operation.Value, "reseller");
        if (reseller is null)
        {
            return null;
        }

        var currency = JsonReading.String(reseller.Value, "currency");
        var amount = JsonReading.Decimal(reseller.Value, "price");
        if (string.IsNullOrWhiteSpace(currency) || currency.Trim().Length != 3 || amount is null or <= 0)
        {
            return null;
        }

        return (currency.Trim().ToUpperInvariant(), amount.Value);
    }

    /// <summary>Keeps a price only when it is in the currency of the registration price.</summary>
    /// <param name="price">The price.</param>
    /// <param name="currency">The currency of the registration price.</param>
    /// <returns>The amount, or <see langword="null"/>.</returns>
    private static decimal? SameCurrency((string Currency, decimal Amount)? price, string currency)
    {
        return price is not null && price.Value.Currency == currency ? price.Value.Amount : null;
    }

    /// <summary>Builds the price table of one period.</summary>
    /// <param name="amount">The one year price, or <see langword="null"/>.</param>
    /// <returns>The table; empty when there is no price.</returns>
    private static IReadOnlyDictionary<int, decimal> OneYearOf(decimal? amount)
    {
        return amount is null
            ? new Dictionary<int, decimal>()
            : new Dictionary<int, decimal> { [OneYear] = amount.Value };
    }
}
