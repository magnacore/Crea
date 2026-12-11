using CommunityToolkit.Mvvm.ComponentModel;
using Crea.Presentation.Resources;

namespace Crea.Presentation.Dialogs;

/// <summary>
/// A modal dialog's logic. The window shows <see cref="Title"/>, a Cancel button and an accept
/// button labelled <see cref="AcceptLabel"/>; accepting runs <see cref="AcceptAsync"/>, which
/// says whether the dialog may close.
/// </summary>
public abstract class DialogViewModel : ObservableObject
{
    /// <summary>The window title.</summary>
    public abstract string Title { get; }

    /// <summary>The accept button's label.</summary>
    public virtual string AcceptLabel => PresentationText.Get("AcceptOk");

    /// <summary>Applies the dialog.</summary>
    /// <returns>Whether the dialog closes (false keeps it open, e.g. a required field is empty).</returns>
    public abstract Task<bool> AcceptAsync();
}

/// <summary>An interval split into a value and a unit, as liferea's spin button and unit list show it.</summary>
public enum IntervalUnit
{
    /// <summary>Minutes.</summary>
    Minutes = 0,

    /// <summary>Hours.</summary>
    Hours = 1,

    /// <summary>Days.</summary>
    Days = 2,
}

/// <summary>Converting minutes to a value and unit and back (liferea's interval spin buttons).</summary>
public static class Intervals
{
    /// <summary>The unit names, in <see cref="IntervalUnit"/> order.</summary>
    public static IReadOnlyList<string> UnitNames => [PresentationText.Get("Minutes"), PresentationText.Get("Hours"), PresentationText.Get("Days")];

    /// <summary>Splits minutes into the largest whole unit (days, else hours, else minutes).</summary>
    /// <param name="minutes">The interval.</param>
    /// <returns>The value and unit.</returns>
    public static (int Value, IntervalUnit Unit) Split(int minutes) =>
        minutes != 0 && minutes % 1440 == 0 ? (minutes / 1440, IntervalUnit.Days)
        : minutes != 0 && minutes % 60 == 0 ? (minutes / 60, IntervalUnit.Hours)
        : (minutes, IntervalUnit.Minutes);

    /// <summary>The minutes of a value in a unit.</summary>
    /// <param name="value">The value.</param>
    /// <param name="unit">The unit.</param>
    /// <returns>The minutes.</returns>
    public static int ToMinutes(int value, IntervalUnit unit) => unit switch
    {
        IntervalUnit.Hours => value * 60,
        IntervalUnit.Days => value * 1440,
        _ => value,
    };
}
