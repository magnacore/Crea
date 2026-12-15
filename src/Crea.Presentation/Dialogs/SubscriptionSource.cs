namespace Crea.Presentation.Dialogs;

/// <summary>What a subscription's source is (the properties dialog's "Type").</summary>
public enum SourceKind
{
    /// <summary>A web address.</summary>
    Url,

    /// <summary>A command whose output is the feed (stored as <c>|command</c>).</summary>
    Command,

    /// <summary>A local file.</summary>
    File,
}

/// <summary>A subscription source taken apart for the properties dialog.</summary>
/// <param name="Kind">URL, command or file.</param>
/// <param name="Text">The address without credentials, the command without <c>|</c>, or the path.</param>
/// <param name="Username">The user name from the address, or null.</param>
/// <param name="Password">The password from the address, or null.</param>
public sealed record SourceParts(SourceKind Kind, string Text, string? Username, string? Password);

/// <summary>
/// Building and reading subscription sources the way liferea's subscription dialog does
/// (ui_subscription_create_url, ui_subscription_dialog_decode_source, subscription_prop_dialog_load).
/// </summary>
public static class SubscriptionSource
{
    /// <summary>
    /// A web address from what the user typed: trimmed, <c>https://</c> added when there is no
    /// scheme, <c>/</c> added when there is no path; with credentials, they go into the address.
    /// </summary>
    /// <param name="text">What was typed.</param>
    /// <param name="username">The user name, or null for none.</param>
    /// <param name="password">The password.</param>
    /// <returns>The address.</returns>
    public static string CreateUrl(string text, string? username = null, string? password = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        string url = text.Trim();
        if (!url.Contains("://", StringComparison.Ordinal))
        {
            url = "https://" + url;
        }

        int hostStart = url.IndexOf("://", StringComparison.Ordinal) + 3;
        if (url.IndexOf('/', hostStart) < 0)
        {
            url += "/";
        }

        if (username is null)
        {
            return url;
        }

        // liferea pasted the credentials in unescaped, so a ':' or '@' in them broke the address.
        int authorityEnd = url.IndexOf('/', hostStart);
        string authority = url[hostStart..authorityEnd];
        int at = authority.LastIndexOf('@');
        string host = at >= 0 ? authority[(at + 1)..] : authority;
        return url[..hostStart] + Uri.EscapeDataString(username) + ":" + Uri.EscapeDataString(password ?? string.Empty) + "@" + host + url[authorityEnd..];
    }

    /// <summary>The source the dialog's fields describe.</summary>
    /// <param name="kind">URL, command or file.</param>
    /// <param name="text">The address, command or path.</param>
    /// <param name="username">The user name when HTTP authentication is on, else null.</param>
    /// <param name="password">The password.</param>
    /// <returns>The source.</returns>
    public static string Encode(SourceKind kind, string text, string? username, string? password)
    {
        ArgumentNullException.ThrowIfNull(text);
        return kind switch
        {
            SourceKind.Command => "|" + text,
            SourceKind.File => text,
            _ => CreateUrl(text, username, password),
        };
    }

    /// <summary>Takes a source apart for the dialog.</summary>
    /// <param name="source">The source.</param>
    /// <returns>Its parts.</returns>
    public static SourceParts Decode(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.StartsWith('|'))
        {
            return new SourceParts(SourceKind.Command, source[1..], null, null);
        }

        int schemeEnd = source.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd < 0)
        {
            return new SourceParts(SourceKind.File, source, null, null);
        }

        int hostStart = schemeEnd + 3;
        int authorityEnd = source.IndexOfAny(['/', '?', '#'], hostStart);
        string authority = authorityEnd < 0 ? source[hostStart..] : source[hostStart..authorityEnd];
        int at = authority.LastIndexOf('@');
        if (at < 0)
        {
            return new SourceParts(SourceKind.Url, source, null, null);
        }

        string userInfo = authority[..at];
        int colon = userInfo.IndexOf(':', StringComparison.Ordinal);
        string user = Uri.UnescapeDataString(colon < 0 ? userInfo : userInfo[..colon]);
        string? password = colon < 0 ? null : Uri.UnescapeDataString(userInfo[(colon + 1)..]);
        string rest = authorityEnd < 0 ? string.Empty : source[authorityEnd..];
        return new SourceParts(SourceKind.Url, source[..hostStart] + authority[(at + 1)..] + rest, user, password);
    }

    /// <summary>
    /// Whether a page may subscribe Crea to an address (the <c>feed:</c> scheme, "Subscribe..."):
    /// web addresses only. A page must never create a command or local file subscription.
    /// </summary>
    /// <param name="source">The source after the <c>feed:</c> prefix was removed.</param>
    /// <returns>True for http and https addresses.</returns>
    public static bool IsSafeFromPage(string? source) =>
        source is not null && Uri.TryCreate(source, UriKind.Absolute, out Uri? uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}
