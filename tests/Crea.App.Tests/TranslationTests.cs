using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Resources;
using System.Runtime.Loader;
using System.Text.RegularExpressions;

namespace Crea.App.Tests;

/// <summary>
/// liferea's translations as Crea ships them (tools/import-translations.py): every translated
/// string belongs to an English one and has exactly its placeholders, so no translation can make
/// string.Format throw or drop a value; the user's language is spoken, plugins included.
/// </summary>
public sealed partial class TranslationTests
{
    /// <summary>Every resource file of Crea's own assemblies: its base name and assembly.</summary>
    private static readonly (string BaseName, Assembly Assembly)[] HostResources =
    [
        ("Crea.Core.Resources.CoreStrings", typeof(Crea.Core.Model.Node).Assembly),
        ("Crea.Parsing.Resources.ParsingStrings", typeof(Crea.Parsing.FeedParser).Assembly),
        ("Crea.Net.Resources.NetStrings", typeof(Crea.Net.UpdateQueue).Assembly),
        ("Crea.Rendering.Resources.RenderingStrings", typeof(Crea.Rendering.PageTheme).Assembly),
        ("Crea.Services.Resources.ServicesStrings", typeof(Crea.Services.CreaRuntime).Assembly),
        ("Crea.Sources.Resources.SourcesStrings", typeof(Crea.Sources.BuiltInSources).Assembly),
        ("Crea.Presentation.Resources.PresentationStrings", typeof(Crea.Presentation.MainViewModel).Assembly),
        ("Crea.App.Resources.AppStrings", typeof(App).Assembly),
    ];

    /// <summary>The languages shipped: the folders of satellite assemblies beside the tests (as beside the app).</summary>
    private static CultureInfo[] Cultures() =>
        [.. Directory.EnumerateDirectories(AppContext.BaseDirectory)
            .Where(static folder => Directory.EnumerateFiles(folder, "*.resources.dll").Any())
            .Select(static folder => CultureInfo.GetCultureInfo(Path.GetFileName(folder)))];

    [GeneratedRegex(@"\{(\d+)(?:[,:][^}]*)?\}")]
    private static partial Regex Placeholder();

    private static string[] Placeholders(string text) => [.. Placeholder().Matches(text).Select(static match => match.Groups[1].Value).Distinct().Order(StringComparer.Ordinal)];

    /// <summary>Every problem of one resource file's translations; <paramref name="checkedSet"/> is told of each language found.</summary>
    private static IEnumerable<string> Problems(ResourceManager manager, string label, Action? checkedSet = null)
    {
        Dictionary<string, string> english = Strings(manager.GetResourceSet(CultureInfo.InvariantCulture, createIfNotExists: true, tryParents: false)!);
        foreach (CultureInfo culture in Cultures())
        {
            if (manager.GetResourceSet(culture, createIfNotExists: true, tryParents: false) is not ResourceSet set)
            {
                continue;
            }

            checkedSet?.Invoke();

            foreach ((string name, string translated) in Strings(set))
            {
                if (!english.TryGetValue(name, out string? source))
                {
                    yield return $"{label} {culture.Name} {name}: no English string";
                    continue;
                }

                string[] wanted = Placeholders(source);
                if (!wanted.SequenceEqual(Placeholders(translated)))
                {
                    yield return $"{label} {culture.Name} {name}: placeholders {string.Join(',', Placeholders(translated))} instead of {string.Join(',', wanted)}";
                }
                else if (wanted.Length > 0)
                {
                    string? error = null;
                    try
                    {
                        _ = string.Format(culture, translated, [.. Enumerable.Range(0, wanted.Max(int.Parse) + 1).Select(static index => (object)index)]);
                    }
                    catch (FormatException exception)
                    {
                        error = exception.Message;
                    }

                    if (error is not null)
                    {
                        yield return $"{label} {culture.Name} {name}: does not format ({error})";
                    }
                }

                if (!source.Contains('_', StringComparison.Ordinal) && translated.Contains('_', StringComparison.Ordinal) && !source.Contains("://", StringComparison.Ordinal))
                {
                    yield return $"{label} {culture.Name} {name}: an access key the English text has none of";
                }
            }
        }
    }

    private static Dictionary<string, string> Strings(ResourceSet set) =>
        set.Cast<DictionaryEntry>().Where(static entry => entry.Value is string).ToDictionary(static entry => (string)entry.Key, static entry => (string)entry.Value!, StringComparer.Ordinal);

    [Fact]
    public void LifereasLanguagesAreShipped()
    {
        string[] cultures = [.. Cultures().Select(static culture => culture.Name)];

        Assert.Contains("de", cultures);
        Assert.Contains("pt-BR", cultures);
        Assert.Contains("zh-CN", cultures);
        Assert.True(cultures.Length >= 35, string.Join(' ', cultures));
    }

    [Fact]
    public void EveryTranslationFitsItsEnglishString()
    {
        int sets = 0;
        List<string> problems = [.. HostResources.SelectMany(resource => Problems(new ResourceManager(resource.BaseName, resource.Assembly), resource.BaseName, () => sets++))];

        Assert.Empty(problems);
        Assert.True(sets > 200, $"only {sets} translations were found"); // 8 files in about 38 languages
    }

    [Fact]
    public void EveryPluginTranslationFitsItsEnglishString()
    {
        List<string> problems = [];
        int sets = 0;
        foreach (string folder in Directory.EnumerateDirectories(Path.Combine(AppContext.BaseDirectory, "plugins")))
        {
            string assembly = Directory.EnumerateFiles(folder, "Crea.Plugins.*.dll").Single();
            PluginContext context = new(assembly);
            try
            {
                Assembly plugin = context.LoadFromAssemblyPath(assembly);
                foreach (string resource in plugin.GetManifestResourceNames().Where(static name => name.EndsWith(".resources", StringComparison.Ordinal)))
                {
                    string baseName = resource[..^".resources".Length];
                    problems.AddRange(Problems(new ResourceManager(baseName, plugin), baseName, () => sets++));
                }
            }
            finally
            {
                context.Unload();
            }
        }

        Assert.Empty(problems);
        Assert.True(sets > 30, $"only {sets} plugin translations were found"); // their satellites resolve from each plugin's folder
    }

    [Fact]
    public void CreaSpeaksTheUsersLanguage()
    {
        CultureInfo before = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
            Assert.Equal("_Beenden", Resources.AppText.Get("Quit")); // de-DE falls back to de
            Assert.Equal("Schlagzeilen", new ResourceManager("Crea.Presentation.Resources.PresentationStrings", typeof(Crea.Presentation.MainViewModel).Assembly).GetString("Headlines", CultureInfo.CurrentUICulture));

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("xh"); // no translation: English
            Assert.Equal("_Quit", Resources.AppText.Get("Quit"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }

    [Fact]
    public void TheAboutWindowCreditsTheTranslators()
    {
        CultureInfo before = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("sv");
            Assert.Contains("Daniel Nylander", Dialogs.AboutWindow.TranslatorCredits());

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US"); // English: no one to credit
            Assert.Null(Dialogs.AboutWindow.TranslatorCredits());
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }

    /// <summary>A plugin's own load context, as Crea gives each plugin, so its satellites resolve from its folder.</summary>
    private sealed class PluginContext(string assembly) : AssemblyLoadContext(isCollectible: true)
    {
        private readonly AssemblyDependencyResolver _resolver = new(assembly);

        protected override Assembly? Load(AssemblyName assemblyName) =>
            _resolver.ResolveAssemblyToPath(assemblyName) is string path ? LoadFromAssemblyPath(path) : null;
    }
}
