using System.Net;

namespace ScrollKeeper.Tests.Support;

/// <summary>Answers requests from a fixed URL → body (or redirect) table; anything else is 404.</summary>
internal sealed class FakeHttpHandler : HttpMessageHandler
{
    private readonly Dictionary<string, byte[]> _responses = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _redirects = new(StringComparer.Ordinal);

    public List<Uri> Requests { get; } = [];

    public FakeHttpHandler Add(string url, byte[] body)
    {
        _responses[url] = body;
        return this;
    }

    /// <summary>Answers <paramref name="url"/> with <c>302 Found</c> to <paramref name="location"/>.</summary>
    public FakeHttpHandler Redirect(string url, string location)
    {
        _redirects[url] = location;
        return this;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request.RequestUri!);

        if (_redirects.TryGetValue(request.RequestUri!.AbsoluteUri, out var location))
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri(location) } });

        var response = _responses.TryGetValue(request.RequestUri!.AbsoluteUri, out var body)
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) }
            : new HttpResponseMessage(HttpStatusCode.NotFound);

        return Task.FromResult(response);
    }
}
