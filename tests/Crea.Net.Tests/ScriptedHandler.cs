using System.Net;

namespace Crea.Net.Tests;

/// <summary>An HTTP handler that answers from a script and records every request it saw.</summary>
internal sealed class ScriptedHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;

    public ScriptedHandler(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        _respond = respond;
    }

    /// <summary>A handler that always answers 200 with <paramref name="body"/>.</summary>
    public static ScriptedHandler Always(string body = "<rss/>") => new(_ => Ok(body));

    public List<HttpRequestMessage> Requests { get; } = [];

    public static HttpResponseMessage Ok(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body) };

    public static HttpResponseMessage Status(int status, string body = "") =>
        new((HttpStatusCode)status) { Content = new StringContent(body) };

    public static HttpResponseMessage Redirect(int status, string location)
    {
        HttpResponseMessage response = Status(status);
        response.Headers.Location = new Uri(location, UriKind.RelativeOrAbsolute);
        return response;
    }

    public string? Header(int request, string name) =>
        Requests[request].Headers.TryGetValues(name, out IEnumerable<string>? values) ? string.Join(",", values) : null;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return Task.FromResult(_respond(request));
    }
}
