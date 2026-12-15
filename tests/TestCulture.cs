using System.Globalization;
using System.Runtime.CompilerServices;

namespace Crea.Tests;

/// <summary>
/// Tests read Crea's English text: Crea speaks the user's language, so on a machine set to German
/// every assertion on a label would fail. Tests of translations set a culture themselves.
/// </summary>
internal static class TestCulture
{
    /// <summary>Runs before any test of the assembly.</summary>
    [ModuleInitializer]
    internal static void SpeakEnglish()
    {
        CultureInfo english = CultureInfo.GetCultureInfo("en-US");
        CultureInfo.DefaultThreadCurrentUICulture = english;
        CultureInfo.CurrentUICulture = english;
    }
}
