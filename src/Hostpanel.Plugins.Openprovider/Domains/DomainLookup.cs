namespace Hostpanel.Plugins.Openprovider.Domains;

/// <summary>What a lookup of a domain in the account found.</summary>
/// <param name="Domain">The domain, or <see langword="null"/> when the account does not hold it or the lookup was refused.</param>
/// <param name="RefusalCode">The vendor code when the lookup itself was refused; zero otherwise.</param>
internal sealed record DomainLookup(OpenproviderDomain? Domain, int RefusalCode)
{
    /// <summary>Gets a lookup that found nothing.</summary>
    internal static DomainLookup Missing { get; } = new(null, 0);

    /// <summary>Gets whether the vendor refused the lookup.</summary>
    internal bool IsRefused => RefusalCode != 0;
}
