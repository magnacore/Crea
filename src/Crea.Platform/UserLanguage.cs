using System.Globalization;

namespace Crea.Platform;

/// <summary>
/// The language Crea speaks. On Linux liferea, through gettext, followed the <c>LANGUAGE</c> list
/// ("de:fr:en": the first language with a translation wins) unless the locale is C or POSIX;
/// .NET reads only <c>LC_ALL</c>, <c>LC_MESSAGES</c> and <c>LANG</c>. Windows and macOS keep
/// the system's language, which .NET already uses.
/// </summary>
public static class UserLanguage
{
    /// <summary>
    /// The culture the user asked for through <c>LANGUAGE</c>, or null when .NET's own choice stands
    /// (not Linux, no <c>LANGUAGE</c>, a C or POSIX locale, or no listed language Crea speaks).
    /// </summary>
    /// <param name="kind">The operating system family.</param>
    /// <param name="environment">Reads an environment variable.</param>
    /// <param name="hasTranslation">Whether Crea has a translation for a culture (English always counts: it is Crea's own text).</param>
    /// <returns>The culture, or null.</returns>
    public static CultureInfo? Resolve(OperatingSystemKind kind, Func<string, string?> environment, Func<CultureInfo, bool> hasTranslation)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(hasTranslation);
        if (kind != OperatingSystemKind.Linux || environment("LANGUAGE") is not { Length: > 0 } list)
        {
            return null;
        }

        // gettext ignores LANGUAGE when messages are not localized at all.
        string locale = new[] { "LC_ALL", "LC_MESSAGES", "LANG" }.Select(environment).FirstOrDefault(static value => !string.IsNullOrEmpty(value)) ?? "C";
        string localeName = locale.Split('.', '@')[0];
        if (localeName is "C" or "POSIX")
        {
            return null;
        }

        foreach (string entry in list.Split(':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (CultureOf(entry) is CultureInfo culture && (culture.TwoLetterISOLanguageName == "en" || hasTranslation(culture) || hasTranslation(culture.Parent)))
            {
                return culture;
            }
        }

        return null;
    }

    /// <summary>A gettext language name (<c>pt_BR</c>, <c>sr@latin</c>, <c>de_DE.UTF-8</c>) as a culture, or null.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The culture, or null when .NET does not know it.</returns>
    public static CultureInfo? CultureOf(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        string plain = name.Split('.', '@')[0].Replace('_', '-');
        if (plain.Length == 0 || plain is "C" or "POSIX")
        {
            return null;
        }

        try
        {
            CultureInfo culture = CultureInfo.GetCultureInfo(plain, predefinedOnly: true);
            return culture.Name.Length == 0 ? null : culture;
        }
        catch (CultureNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// Applies <see cref="Resolve"/> for this process, before any text is shown: a translation
    /// exists where the app has a folder of satellite assemblies for the culture.
    /// </summary>
    public static void ApplyForCurrentUser()
    {
        OperatingSystemKind kind = OperatingSystem.IsWindows() ? OperatingSystemKind.Windows
            : OperatingSystem.IsMacOS() ? OperatingSystemKind.MacOs
            : OperatingSystemKind.Linux;
        if (Resolve(kind, Environment.GetEnvironmentVariable, static culture => Directory.Exists(Path.Combine(AppContext.BaseDirectory, culture.Name))) is CultureInfo chosen)
        {
            CultureInfo.DefaultThreadCurrentUICulture = chosen;
            CultureInfo.CurrentUICulture = chosen;
        }
    }
}
