using System.Collections.Concurrent;
using System.Net;
using System.Text;

namespace Hostpanel.Plugins.Openprovider.Tests.Support;

/// <summary>
/// An in-memory stand-in for the Openprovider API. Replies are queued per method and path (the query is ignored); the
/// last reply of a queue repeats. Every request is recorded with its body, so a test can count orders and check what was
/// sent. A reply can also hang until the caller gives up, to test a timeout.
/// </summary>
internal sealed class StubHttpServer : HttpMessageHandler
{
    /// <summary>The queued replies per route.</summary>
    private readonly ConcurrentDictionary<string, Queue<StubReply>> _routes = new(StringComparer.Ordinal);

    /// <summary>Every request received.</summary>
    private readonly ConcurrentQueue<StubRequest> _requests = new();

    /// <summary>Gets every request received, in order.</summary>
    internal IReadOnlyList<StubRequest> Requests => _requests.ToList();

    /// <summary>Queues a JSON reply.</summary>
    /// <param name="method">The method.</param>
    /// <param name="path">The path after the API version, such as <c>domains/check</c>.</param>
    /// <param name="json">The body.</param>
    /// <param name="status">The HTTP status.</param>
    /// <returns>The server, for chaining.</returns>
    internal StubHttpServer On(HttpMethod method, string path, string json, HttpStatusCode status = HttpStatusCode.OK)
    {
        Enqueue(method, path, new StubReply(status, json, false));
        return this;
    }

    /// <summary>Queues a JSON reply that is sent only after a delay, so concurrent callers overlap.</summary>
    /// <param name="method">The method.</param>
    /// <param name="path">The path.</param>
    /// <param name="json">The body.</param>
    /// <param name="delay">How long the reply waits.</param>
    /// <returns>The server, for chaining.</returns>
    internal StubHttpServer OnSlow(HttpMethod method, string path, string json, TimeSpan delay)
    {
        Enqueue(method, path, new StubReply(HttpStatusCode.OK, json, false, delay));
        return this;
    }

    /// <summary>Queues a reply that never comes, so the caller's deadline passes.</summary>
    /// <param name="method">The method.</param>
    /// <param name="path">The path.</param>
    /// <returns>The server, for chaining.</returns>
    internal StubHttpServer Hang(HttpMethod method, string path)
    {
        Enqueue(method, path, new StubReply(HttpStatusCode.OK, string.Empty, true));
        return this;
    }

    /// <summary>Counts the requests to a route.</summary>
    /// <param name="method">The method.</param>
    /// <param name="path">The path.</param>
    /// <returns>The count.</returns>
    internal int Count(HttpMethod method, string path)
    {
        return _requests.Count(request => request.Method == method && request.Path == path);
    }

    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var uri = request.RequestUri ?? throw new InvalidOperationException("A request without an address.");
        var path = uri.AbsolutePath.StartsWith("/v1/", StringComparison.Ordinal) ? uri.AbsolutePath["/v1/".Length..] : uri.AbsolutePath;
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        _requests.Enqueue(new StubRequest(request.Method, path, uri.Query, request.Headers.Authorization?.ToString(), body));

        if (!_routes.TryGetValue(Key(request.Method, path), out var queue) || queue.Count == 0)
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound)
            {
                RequestMessage = request,
                Content = new StringContent("{\"code\":404,\"desc\":\"no stub\"}", Encoding.UTF8, "application/json"),
            };
        }

        StubReply reply;
        lock (queue)
        {
            reply = queue.Count > 1 ? queue.Dequeue() : queue.Peek();
        }

        if (reply.Hang)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }

        if (reply.Delay > TimeSpan.Zero)
        {
            await Task.Delay(reply.Delay, cancellationToken);
        }

        return new HttpResponseMessage(reply.Status)
        {
            RequestMessage = request,
            Content = new StringContent(reply.Json, Encoding.UTF8, "application/json"),
        };
    }

    /// <summary>Adds a reply to a route.</summary>
    /// <param name="method">The method.</param>
    /// <param name="path">The path.</param>
    /// <param name="reply">The reply.</param>
    private void Enqueue(HttpMethod method, string path, StubReply reply)
    {
        var queue = _routes.GetOrAdd(Key(method, path), _ => new Queue<StubReply>());
        lock (queue)
        {
            queue.Enqueue(reply);
        }
    }

    /// <summary>Builds the key of a route.</summary>
    /// <param name="method">The method.</param>
    /// <param name="path">The path.</param>
    /// <returns>The key.</returns>
    private static string Key(HttpMethod method, string path)
    {
        return method.Method + " " + path;
    }
}
