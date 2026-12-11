using Avalonia.Threading;
using Crea.Presentation;
using Crea.Rendering;
using Xilium.CefGlue;
using Xilium.CefGlue.Common.Shared;

namespace Crea.App.Web;

/// <summary>
/// The schemes Chromium hands to Crea (liferea registered liferea:, feed: and gopher: with WebKit):
/// <c>crea:</c> and <c>gopher:</c> are answered by <see cref="WebContentServer"/>; <c>feed:</c>
/// subscribes and returns nothing (links are normally caught before they load). No scheme is
/// fetch- or CORS-enabled and no answer carries CORS headers, so a web page in a tab cannot read
/// Crea's rendered pages (which hold the user's items) with <c>fetch</c>.
/// </summary>
public static class CreaSchemes
{
    private static WebContentServer? s_server;
    private static Action<string>? s_subscribe;

    /// <summary>The schemes to register when Chromium starts (before the runtime exists).</summary>
    /// <returns>The scheme registrations.</returns>
    public static CustomScheme[] Registrations() =>
    [
        new CustomScheme
        {
            SchemeName = RenderingAssets.Scheme,
            SchemeHandlerFactory = new Factory(),
            IsStandard = true,
            IsSecure = true,

            // Only crea: pages may load crea: addresses: web pages cannot embed Crea's pages.
            IsLocal = true,
        },
        new CustomScheme
        {
            SchemeName = "gopher",
            SchemeHandlerFactory = new Factory(),
            IsStandard = true,
        },
        new CustomScheme
        {
            SchemeName = "feed",
            SchemeHandlerFactory = new Factory(),
        },
    ];

    /// <summary>Connects the schemes to the running Crea.</summary>
    /// <param name="server">Answers crea: and gopher: requests.</param>
    /// <param name="subscribe">Subscribes to a feed: address (called on the UI thread).</param>
    public static void Attach(WebContentServer server, Action<string> subscribe)
    {
        Volatile.Write(ref s_subscribe, subscribe);
        Volatile.Write(ref s_server, server);
    }

    private sealed class Factory : CefSchemeHandlerFactory
    {
        protected override CefResourceHandler Create(CefBrowser browser, CefFrame frame, string schemeName, CefRequest request) => new Handler();
    }

    /// <summary>One request: answered asynchronously, then read out in pieces.</summary>
    private sealed class Handler : CefResourceHandler
    {
        private readonly CancellationTokenSource _cancel = new();
        private WebResponse _response = WebResponse.NotFound;
        private int _offset;

        protected override bool Open(CefRequest request, out bool handleRequest, CefCallback callback)
        {
            string url = request.Url;
            if (url.StartsWith("feed:", StringComparison.OrdinalIgnoreCase))
            {
                if (Volatile.Read(ref s_subscribe) is Action<string> subscribe)
                {
                    Dispatcher.UIThread.Post(() => subscribe(url));
                }

                _response = new WebResponse(200, "text/plain", []);
                handleRequest = true;
                return true;
            }

            if (Volatile.Read(ref s_server) is not WebContentServer server)
            {
                handleRequest = true;
                return true;
            }

            handleRequest = false;
            _ = AnswerAsync(server, url, callback);
            return true;
        }

        protected override void GetResponseHeaders(CefResponse response, out long responseLength, out string redirectUrl)
        {
            response.Status = _response.Status;
            response.StatusText = _response.Status == 200 ? "OK" : "Not Found";
            string[] type = _response.MimeType.Split(';', 2, StringSplitOptions.TrimEntries);
            response.MimeType = type[0];
            if (type.Length > 1 && type[1].StartsWith("charset=", StringComparison.OrdinalIgnoreCase))
            {
                response.Charset = type[1]["charset=".Length..];
            }

            responseLength = _response.Data.Length;
            redirectUrl = null!;
        }

        protected override bool Skip(long bytesToSkip, out long bytesSkipped, CefResourceSkipCallback callback)
        {
            int skipped = (int)Math.Min(bytesToSkip, _response.Data.Length - _offset);
            _offset += skipped;
            bytesSkipped = skipped;
            return skipped > 0;
        }

        protected override bool Read(Stream response, int bytesToRead, out int bytesRead, CefResourceReadCallback callback)
        {
            int count = Math.Min(bytesToRead, _response.Data.Length - _offset);
            if (count <= 0)
            {
                bytesRead = 0;
                return false;
            }

            response.Write(_response.Data, _offset, count);
            _offset += count;
            bytesRead = count;
            return true;
        }

        protected override void Cancel() => _cancel.Cancel();

        private async Task AnswerAsync(WebContentServer server, string url, CefCallback callback)
        {
            try
            {
                _response = await server.GetAsync(url, _cancel.Token).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is OperationCanceledException or IOException or InvalidOperationException)
            {
                _response = WebResponse.NotFound;
            }
            finally
            {
                callback.Continue();
            }
        }
    }
}
