using System.Globalization;
using Crea.Net.Resources;

namespace Crea.Net.Fetching;

/// <summary>Explains a failed download to the user (liferea's network_strerror), localized.</summary>
public static class HttpStatusText
{
    private static readonly HashSet<int> Known = [0, 301, 401, 402, 403, 404, 405, 406, 407, 408, 410, 429, 500, 501, 502, 503, 504, 505];

    /// <summary>The explanation for an HTTP status (0: cancelled or no response).</summary>
    /// <param name="status">The status.</param>
    /// <returns>The text; a generic one for statuses liferea did not explain.</returns>
    public static string Describe(int status) =>
        NetText.Get(Known.Contains(status) ? "Status" + status.ToString(CultureInfo.InvariantCulture) : "StatusUnknown");
}
