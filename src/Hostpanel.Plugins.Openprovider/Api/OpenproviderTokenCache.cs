using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace Hostpanel.Plugins.Openprovider.Api;

/// <summary>
/// Keeps the bearer token of each account in memory, so every call does not log in again. The key is a SHA-256 hash of
/// the address, user name and password: a changed password starts a new session, and no credential is held as text.
/// Nothing is written to disk or to the plugin store.
/// </summary>
internal sealed class OpenproviderTokenCache
{
    /// <summary>The tokens by account key.</summary>
    private readonly ConcurrentDictionary<string, OpenproviderToken> _tokens = new(StringComparer.Ordinal);

    /// <summary>One login gate per account key, so concurrent calls of one account log in once.</summary>
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _logins = new(StringComparer.Ordinal);

    /// <summary>Reads a token that is still fresh.</summary>
    /// <param name="credentials">The account.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The token, or <see langword="null"/> when there is none or it is due for refresh.</returns>
    internal OpenproviderToken? Get(OpenproviderCredentials credentials, DateTimeOffset now)
    {
        if (_tokens.TryGetValue(KeyOf(credentials), out var token) && token.RefreshAfter > now)
        {
            return token;
        }

        return null;
    }

    /// <summary>Stores the token of a fresh login.</summary>
    /// <param name="credentials">The account.</param>
    /// <param name="token">The token.</param>
    internal void Set(OpenproviderCredentials credentials, OpenproviderToken token)
    {
        _tokens[KeyOf(credentials)] = token;
    }

    /// <summary>Drops a token the vendor no longer accepts, unless another call already replaced it.</summary>
    /// <param name="credentials">The account.</param>
    /// <param name="token">The token that was refused.</param>
    internal void Invalidate(OpenproviderCredentials credentials, OpenproviderToken token)
    {
        _tokens.TryRemove(new KeyValuePair<string, OpenproviderToken>(KeyOf(credentials), token));
    }

    /// <summary>
    /// Returns the gate that serializes the logins of an account. Only one caller logs in at a time; the others wait and
    /// then take the token it stored. The gates live as long as the cache, one per account the plugin has served.
    /// </summary>
    /// <param name="credentials">The account.</param>
    /// <returns>The account's login gate.</returns>
    internal SemaphoreSlim LoginGate(OpenproviderCredentials credentials)
    {
        return _logins.GetOrAdd(KeyOf(credentials), _ => new SemaphoreSlim(1, 1));
    }

    /// <summary>Builds the cache key of an account.</summary>
    /// <param name="credentials">The account.</param>
    /// <returns>A hex SHA-256 hash.</returns>
    private static string KeyOf(OpenproviderCredentials credentials)
    {
        var material = string.Join('\n', credentials.BaseUri.AbsoluteUri, credentials.Username, credentials.Password);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(material)));
    }
}
