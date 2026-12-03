using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Hostpanel.Plugins.Openprovider.Json;
using Hostpanel.Sdk.Plugins.Http;
using Hostpanel.Sdk.Plugins.Provisioning;

namespace Hostpanel.Plugins.Openprovider.Api;

/// <summary>
/// Sends requests to the Openprovider REST API on the host's transport: logs in with the user name and password, keeps the
/// bearer token, logs in once per account even when calls run concurrently, logs in again once when the token is refused, and reads every answer with a size limit and a deadline.
/// It never logs and never puts a credential, a token or the vendor's text into an exception.
/// </summary>
internal sealed class OpenproviderApi
{
    /// <summary>The largest answer read; a TLD page with prices is the biggest documented answer.</summary>
    private const int MaxBodyBytes = 4 * 1024 * 1024;

    /// <summary>The path of the login, relative to the API address.</summary>
    private const string LoginPath = "auth/login";

    /// <summary>The address sent at login when no allow-listed address is saved, as the vendor's guide shows.</summary>
    private const string AnyClientIp = "0.0.0.0";

    /// <summary>The media type of every request and answer.</summary>
    private const string JsonMediaType = "application/json";

    /// <summary>
    /// How long a token is used before the plugin logs in again. The vendor documents a lifetime of 48 hours; a quarter of
    /// that leaves a wide margin, and a refused token is replaced at once anyway.
    /// </summary>
    private static readonly TimeSpan TokenLifetime = TimeSpan.FromHours(12);

    /// <summary>The host's transport, the only way to reach the vendor.</summary>
    private readonly IPanelTransport _transport;

    /// <summary>Sends with deadlines and checks where answers came from.</summary>
    private readonly PluginHttp _http;

    /// <summary>The clock of the token lifetime.</summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>The bearer tokens per account.</summary>
    private readonly OpenproviderTokenCache _tokens;

    /// <summary>The deadlines of a call.</summary>
    private readonly OpenproviderTimeouts _timeouts;

    /// <summary>Initializes the client.</summary>
    /// <param name="transport">The host's transport.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="tokens">The token cache, shared by every call of the plugin.</param>
    /// <param name="timeouts">The deadlines.</param>
    internal OpenproviderApi(IPanelTransport transport, TimeProvider timeProvider, OpenproviderTokenCache tokens, OpenproviderTimeouts timeouts)
    {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(tokens);
        ArgumentNullException.ThrowIfNull(timeouts);

        _transport = transport;
        _timeProvider = timeProvider;
        _http = new PluginHttp(timeProvider);
        _tokens = tokens;
        _timeouts = timeouts;
    }

    /// <summary>Sends an authenticated GET request.</summary>
    /// <param name="credentials">The account.</param>
    /// <param name="relativePath">The path and query, relative to the API address, without a leading slash.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The vendor's answer, success or refusal.</returns>
    /// <exception cref="OpenproviderAuthenticationException">The credentials were refused.</exception>
    /// <exception cref="OpenproviderUnavailableException">The outcome is unknown.</exception>
    /// <exception cref="PluginHttpException">The vendor could not be reached in time.</exception>
    internal Task<OpenproviderReply> GetAsync(OpenproviderCredentials credentials, string relativePath, CancellationToken ct)
    {
        return SendAsync(credentials, HttpMethod.Get, relativePath, null, ct);
    }

    /// <summary>Sends an authenticated request.</summary>
    /// <param name="credentials">The account.</param>
    /// <param name="method">The HTTP method.</param>
    /// <param name="relativePath">The path and query, relative to the API address, without a leading slash.</param>
    /// <param name="body">The JSON body, or <see langword="null"/>.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The vendor's answer, success or refusal.</returns>
    /// <exception cref="OpenproviderAuthenticationException">The credentials were refused.</exception>
    /// <exception cref="OpenproviderUnavailableException">The outcome is unknown.</exception>
    /// <exception cref="PluginHttpException">The vendor could not be reached in time.</exception>
    internal async Task<OpenproviderReply> SendAsync(
        OpenproviderCredentials credentials,
        HttpMethod method,
        string relativePath,
        JsonObject? body,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(credentials);
        ArgumentNullException.ThrowIfNull(method);
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);

        var token = _tokens.Get(credentials, _timeProvider.GetUtcNow()) ?? await FreshTokenAsync(credentials, null, ct);
        var reply = await SendOnceAsync(credentials, method, relativePath, body, token, ct);
        if (!reply.IsAuthenticationFailure)
        {
            return reply;
        }

        // A refused token is not proof the request did nothing harmful, but the vendor refuses before it acts, so one
        // fresh login and one repeat is safe. A second refusal is the credentials, not the token.
        _tokens.Invalidate(credentials, token);
        token = await FreshTokenAsync(credentials, token, ct);
        reply = await SendOnceAsync(credentials, method, relativePath, body, token, ct);
        if (reply.IsAuthenticationFailure)
        {
            _tokens.Invalidate(credentials, token);
            throw new OpenproviderAuthenticationException();
        }

        return reply;
    }

    /// <summary>
    /// Returns a usable token, logging in at most once per account at a time: concurrent callers wait on the account's
    /// login gate, and whoever enters after a login takes the token it stored instead of logging in again.
    /// </summary>
    /// <param name="credentials">The account.</param>
    /// <param name="refused">The token the vendor just refused, which must not be handed out again, or <see langword="null"/>.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>A fresh token.</returns>
    /// <exception cref="OpenproviderAuthenticationException">The credentials were refused.</exception>
    /// <exception cref="OpenproviderUnavailableException">The answer was not a token.</exception>
    /// <exception cref="PluginHttpException">The vendor could not be reached in time.</exception>
    private async Task<OpenproviderToken> FreshTokenAsync(
        OpenproviderCredentials credentials,
        OpenproviderToken? refused,
        CancellationToken ct)
    {
        var gate = _tokens.LoginGate(credentials);
        await gate.WaitAsync(ct);
        try
        {
            var current = _tokens.Get(credentials, _timeProvider.GetUtcNow());
            if (current is not null && current != refused)
            {
                return current;
            }

            return await LoginAsync(credentials, ct);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Logs in with the user name and password and keeps the token.</summary>
    /// <param name="credentials">The account.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The new token.</returns>
    /// <exception cref="OpenproviderAuthenticationException">The credentials were refused.</exception>
    /// <exception cref="OpenproviderUnavailableException">The answer was not a token.</exception>
    /// <exception cref="PluginHttpException">The vendor could not be reached in time.</exception>
    internal async Task<OpenproviderToken> LoginAsync(OpenproviderCredentials credentials, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(credentials);

        var body = new JsonObject
        {
            ["username"] = credentials.Username,
            ["password"] = credentials.Password,
            ["ip"] = credentials.ClientIp ?? AnyClientIp,
        };

        var reply = await SendOnceAsync(credentials, HttpMethod.Post, LoginPath, body, null, ct);
        if (reply.IsAuthenticationFailure)
        {
            throw new OpenproviderAuthenticationException();
        }

        var value = reply.IsSuccess ? JsonReading.String(reply.Data, "token") : null;
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new OpenproviderUnavailableException();
        }

        var token = new OpenproviderToken(value, _timeProvider.GetUtcNow().Add(TokenLifetime));
        _tokens.Set(credentials, token);
        return token;
    }

    /// <summary>Sends one request and reads the envelope.</summary>
    /// <param name="credentials">The account.</param>
    /// <param name="method">The HTTP method.</param>
    /// <param name="relativePath">The path and query, relative to the API address.</param>
    /// <param name="body">The JSON body, or <see langword="null"/>.</param>
    /// <param name="token">The bearer token, or <see langword="null"/> for the login.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The answer.</returns>
    /// <exception cref="OpenproviderUnavailableException">The outcome is unknown.</exception>
    /// <exception cref="PluginHttpException">The vendor could not be reached in time.</exception>
    private async Task<OpenproviderReply> SendOnceAsync(
        OpenproviderCredentials credentials,
        HttpMethod method,
        string relativePath,
        JsonObject? body,
        OpenproviderToken? token,
        CancellationToken ct)
    {
        var address = new Uri(credentials.BaseUri, relativePath);
        if (!string.Equals(address.Host, credentials.BaseUri.Host, StringComparison.OrdinalIgnoreCase)
            || address.Port != credentials.BaseUri.Port
            || address.Scheme != credentials.BaseUri.Scheme)
        {
            // A relative path must never move the request, and the credential with it, to another origin.
            throw new InvalidOperationException("A request path left the configured API address.");
        }

        using var request = new HttpRequestMessage(method, address);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(JsonMediaType));
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Value);
        }

        if (body is not null)
        {
            request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, JsonMediaType);
        }

        var client = _transport.CreateClient();
        using var response = await _http.SendAsync(client, request, _timeouts.Request, ct);
        PluginHttp.EnsureFinalHost(response, credentials.BaseUri);

        var status = (int)response.StatusCode;
        if (status is >= 300 and < 400 || status >= 500)
        {
            // The host does not follow redirects, and a server error says nothing about whether the call took effect.
            throw new OpenproviderUnavailableException();
        }

        var bytes = await _http.ReadBoundedAsync(response, MaxBodyBytes, _timeouts.Request, ct);
        return Parse(response.StatusCode, bytes);
    }

    /// <summary>Reads the documented envelope <c>{ code, desc, data }</c>.</summary>
    /// <param name="status">The HTTP status.</param>
    /// <param name="bytes">The body.</param>
    /// <returns>The answer.</returns>
    /// <exception cref="OpenproviderUnavailableException">The body is not the envelope.</exception>
    private static OpenproviderReply Parse(HttpStatusCode status, byte[] bytes)
    {
        if (bytes.Length == 0)
        {
            if (status == HttpStatusCode.Unauthorized)
            {
                return new OpenproviderReply(status, OpenproviderErrorCodes.AuthenticationFailed, default);
            }

            throw new OpenproviderUnavailableException();
        }

        try
        {
            using var document = JsonDocument.Parse(bytes);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("code", out var codeElement)
                || !codeElement.TryGetInt32(out var code))
            {
                if (status == HttpStatusCode.Unauthorized)
                {
                    return new OpenproviderReply(status, OpenproviderErrorCodes.AuthenticationFailed, default);
                }

                throw new OpenproviderUnavailableException();
            }

            var data = root.TryGetProperty("data", out var dataElement) ? dataElement.Clone() : default;
            return new OpenproviderReply(status, code, data);
        }
        catch (JsonException)
        {
            throw new OpenproviderUnavailableException();
        }
    }
}
