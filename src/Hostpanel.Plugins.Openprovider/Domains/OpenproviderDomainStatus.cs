namespace Hostpanel.Plugins.Openprovider.Domains;

/// <summary>
/// The domain status codes the plugin acts on. The reference documents <c>status</c> only as a string; the codes below
/// are the ones the vendor's control panel and older API guides use (see the README, "Unverified"). Any other status is
/// treated as an order still in progress, so the host keeps polling and never reports a domain as registered too early.
/// </summary>
internal static class OpenproviderDomainStatus
{
    /// <summary>Active: the registration or transfer is complete.</summary>
    internal const string Active = "ACT";

    /// <summary>Failed: the order did not complete.</summary>
    internal const string Failed = "FAI";

    /// <summary>Deleted.</summary>
    internal const string Deleted = "DEL";

    /// <summary>Tells whether a status is active.</summary>
    /// <param name="status">The vendor status.</param>
    /// <returns><see langword="true"/> when the domain is active.</returns>
    internal static bool IsActive(string? status)
    {
        return string.Equals(status, Active, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Tells whether a status is final and not active.</summary>
    /// <param name="status">The vendor status.</param>
    /// <returns><see langword="true"/> when the order failed or the domain is gone.</returns>
    internal static bool IsDead(string? status)
    {
        return string.Equals(status, Failed, StringComparison.OrdinalIgnoreCase)
            || string.Equals(status, Deleted, StringComparison.OrdinalIgnoreCase);
    }
}
