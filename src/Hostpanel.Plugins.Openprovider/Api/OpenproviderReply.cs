using System.Net;
using System.Text.Json;

namespace Hostpanel.Plugins.Openprovider.Api;

/// <summary>
/// One answer of the API: the HTTP status, the vendor's <c>code</c> (zero for success) and its <c>data</c>. The vendor's
/// <c>desc</c> text is never kept, because it can repeat a domain or a contact detail.
/// </summary>
/// <param name="Status">The HTTP status.</param>
/// <param name="Code">The vendor code; zero means success.</param>
/// <param name="Data">The <c>data</c> member, or an undefined element when absent.</param>
internal sealed record OpenproviderReply(HttpStatusCode Status, int Code, JsonElement Data)
{
    /// <summary>Gets whether the call succeeded.</summary>
    internal bool IsSuccess => Code == 0 && (int)Status is >= 200 and < 300;

    /// <summary>Gets whether the vendor refused the token or the credentials.</summary>
    internal bool IsAuthenticationFailure =>
        Status == HttpStatusCode.Unauthorized || OpenproviderErrorCodes.IsAuthentication(Code);
}
