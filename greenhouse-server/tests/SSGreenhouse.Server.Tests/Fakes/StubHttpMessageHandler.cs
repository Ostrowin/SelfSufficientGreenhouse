using System.Net;
using System.Text;

namespace SSGreenhouse.Server.Tests.Fakes;

/// <summary>
/// Canned HTTP responses for the dashboard's API client, plus a record of the
/// requests it made (so we can assert the URLs/query strings it builds).
/// </summary>
public sealed class StubHttpMessageHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

    public List<HttpRequestMessage> Requests { get; } = [];
    public Uri? LastRequestUri => Requests.LastOrDefault()?.RequestUri;

    public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        => _responder = responder;

    /// <summary>Always answer with this body and status.</summary>
    public static StubHttpMessageHandler Returning(string json, HttpStatusCode status = HttpStatusCode.OK)
        => new(_ => new HttpResponseMessage(status)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        });

    /// <summary>Simulate a dead server (connection refused / DNS failure).</summary>
    public static StubHttpMessageHandler Unreachable()
        => new(_ => throw new HttpRequestException("Connection refused"));

    /// <summary>Simulate a request that never comes back in time.</summary>
    public static StubHttpMessageHandler TimingOut()
        => new(_ => throw new TaskCanceledException("timeout"));

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return Task.FromResult(_responder(request));
    }
}
