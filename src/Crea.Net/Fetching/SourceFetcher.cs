using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Xsl;
using Crea.Core.Markup;
using Crea.Net.Resources;
using Crea.Parsing;
using Crea.Platform;

namespace Crea.Net.Fetching;

/// <summary>
/// Runs a subscription's post-filter over downloaded data (liferea's update_apply_filter): a filter
/// ending in ".xsl" is an XSLT stylesheet file, anything else a command that reads the data on
/// standard input and writes the filtered feed.
/// </summary>
public static class FilterRunner
{
    /// <summary>Applies <paramref name="filter"/> to the data of <paramref name="result"/>.</summary>
    /// <param name="result">The fetch result with data.</param>
    /// <param name="filter">The filter.</param>
    /// <param name="timeout">How long a filter command may run.</param>
    /// <param name="cancellationToken">Cancels the filter.</param>
    /// <returns>The result with filtered data, or empty data and filter errors.</returns>
    public static async Task<UpdateResult> ApplyAsync(UpdateResult result, string filter, TimeSpan timeout, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentException.ThrowIfNullOrEmpty(filter);
        byte[] data = result.Data ?? [];
        if (filter.Length > 4 && filter.EndsWith(".xsl", StringComparison.Ordinal))
        {
            return ApplyXslt(result, data, filter);
        }

        CommandResult outcome = await ShellCommand.RunAsync(filter, data, timeout, cancellationToken).ConfigureAwait(false);
        if (!outcome.Started)
        {
            return result with { Data = [], FilterErrors = NetText.Get("CommandNotStarted", filter) };
        }

        return outcome.TimedOut || outcome.ExitCode != 0
            ? result with { Data = [], FilterErrors = NetText.Get("FilterExited", filter, outcome.TimedOut ? "timeout" : outcome.ExitCode.ToString(CultureInfo.InvariantCulture)) }
            : result with { Data = outcome.Output };
    }

    /// <summary>
    /// XSLT filter. The input is parsed with Crea's safe parser; the stylesheet may include local
    /// files but cannot run scripts or the document() function. liferea returned no data and no
    /// error on failure; Crea reports why.
    /// </summary>
    private static UpdateResult ApplyXslt(UpdateResult result, byte[] data, string stylesheet)
    {
        List<string> errors = [];
        XDocument? source = XmlDocumentParser.Parse(FeedText.Decode(data), errors);
        if (source is null)
        {
            return result with { Data = [], FilterErrors = NetText.Get("FilterXsltFailed", stylesheet, string.Join("; ", errors)) };
        }

        try
        {
            XslCompiledTransform transform = new();
            transform.Load(stylesheet, new XsltSettings(enableDocumentFunction: false, enableScript: false), new XmlUrlResolver());
            using MemoryStream output = new();
            XmlWriterSettings settings = transform.OutputSettings?.Clone() ?? new XmlWriterSettings();
            settings.Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            using (XmlReader reader = source.CreateReader())
            using (XmlWriter writer = XmlWriter.Create(output, settings))
            {
                transform.Transform(reader, writer);
            }

            return result with { Data = output.ToArray() };
        }
        catch (Exception exception) when (exception is XsltException or XmlException or IOException or UnauthorizedAccessException)
        {
            return result with { Data = [], FilterErrors = NetText.Get("FilterXsltFailed", stylesheet, exception.Message) };
        }
    }
}

/// <summary>
/// Fetches any source by kind (liferea's update_job_execute): '|' commands, local files, gopher,
/// and http(s). The post-filter runs on whatever data was fetched (liferea's update_job_finished).
/// </summary>
/// <param name="http">The HTTP fetcher.</param>
/// <param name="commandTimeout">How long commands and filters may run.</param>
public sealed class SourceFetcher(HttpFetcher http, TimeSpan commandTimeout) : IUpdateFetcher
{
    private readonly HttpFetcher _http = http ?? throw new ArgumentNullException(nameof(http));

    /// <inheritdoc />
    public async Task<UpdateResult> FetchAsync(UpdateRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        UpdateResult result = await FetchRawAsync(request, cancellationToken).ConfigureAwait(false);
        return result.Data is not null && request.FilterCommand is { Length: > 0 } filter
            ? await FilterRunner.ApplyAsync(result, filter, commandTimeout, cancellationToken).ConfigureAwait(false)
            : result;
    }

    /// <inheritdoc />
    /// <remarks>
    /// http(s) and gopher downloads, unless a filter command runs on the result: commands and
    /// local files keep a worker busy, so they stay within <c>max-update-threads</c>.
    /// </remarks>
    public bool WaitsOnNetwork(UpdateRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        string source = request.Source;
        bool download = source.StartsWith("gopher://", StringComparison.Ordinal)
            || source.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || source.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        return download && request.FilterCommand is not { Length: > 0 };
    }

    private Task<UpdateResult> FetchRawAsync(UpdateRequest request, CancellationToken cancellationToken)
    {
        string source = request.Source;
        if (!request.AllowLocalSources && (source.StartsWith('|') || FileFetcher.Handles(source)))
        {
            // A server-provided address (online account, remote OPML list) must never run a command or read a local file.
            return Task.FromResult(new UpdateResult { Source = source, UpdateError = NetText.Get("NotAWebSource", source) });
        }

        if (source.StartsWith('|'))
        {
            return CommandFetcher.FetchAsync(request, commandTimeout, cancellationToken);
        }

        if (FileFetcher.Handles(source))
        {
            return FileFetcher.FetchAsync(request, cancellationToken);
        }

        if (source.StartsWith("gopher://", StringComparison.Ordinal))
        {
            return GopherFetcher.FetchAsync(request, cancellationToken);
        }

        return source.Contains("://", StringComparison.Ordinal)
            ? _http.FetchAsync(request, cancellationToken)
            : Task.FromResult(new UpdateResult { Source = source, UpdateError = NetText.Get("UnhandledSource", source) });
    }
}
