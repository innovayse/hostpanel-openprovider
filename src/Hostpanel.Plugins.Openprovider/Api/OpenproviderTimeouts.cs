namespace Hostpanel.Plugins.Openprovider.Api;

/// <summary>The deadlines of one API call.</summary>
/// <param name="Request">The deadline of sending the request, and separately of reading the answer.</param>
internal sealed record OpenproviderTimeouts(TimeSpan Request)
{
    /// <summary>Gets the deadlines used in production.</summary>
    internal static OpenproviderTimeouts Default { get; } = new(TimeSpan.FromSeconds(30));
}
