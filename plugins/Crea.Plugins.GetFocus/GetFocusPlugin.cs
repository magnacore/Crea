using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Crea.Sdk;
using Crea.Plugins.GetFocus.Resources;

namespace Crea.Plugins.GetFocus;

/// <summary>
/// liferea's getfocus plugin: the feed list is dimmed (opacity 0.3 by default) while the pointer is
/// elsewhere and fully shown while it is over it. The settings view sets the opacity (liferea had
/// to disable its own: its settings did not persist).
/// </summary>
public sealed class GetFocusPlugin : IShellPlugin, IConfigurablePlugin
{
    /// <summary>The setting holding the dimmed opacity.</summary>
    public const string OpacityKey = "opacity";

    /// <summary>liferea's default opacity.</summary>
    public const double DefaultOpacity = 0.3;

    private IPluginContext? _context;
    private Control? _feedList;

    /// <summary>The opacity of the feed list while the pointer is elsewhere.</summary>
    public double Opacity =>
        _context?.Settings.Get(OpacityKey) is string text && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && value is >= 0.05 and <= 1
            ? value
            : DefaultOpacity;

    /// <inheritdoc />
    public void Activate(IPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
        if (context.Shell?.FeedListView is not Control feedList)
        {
            return;
        }

        _feedList = feedList;
        feedList.PointerEntered += OnEntered;
        feedList.PointerExited += OnExited;
        Leave();
    }

    /// <inheritdoc />
    public void Deactivate()
    {
        if (_feedList is not null)
        {
            _feedList.PointerEntered -= OnEntered;
            _feedList.PointerExited -= OnExited;
            _feedList.Opacity = 1; // liferea's deactivate showed the list fully again
        }

        _feedList = null;
        _context = null;
    }

    /// <summary>The pointer is over the feed list: show it fully.</summary>
    public void Enter()
    {
        if (_feedList is not null)
        {
            _feedList.Opacity = 1;
        }
    }

    /// <summary>The pointer left the feed list: dim it.</summary>
    public void Leave()
    {
        if (_feedList is not null)
        {
            _feedList.Opacity = Opacity;
        }
    }

    /// <summary>Sets the dimmed opacity and applies it.</summary>
    /// <param name="opacity">The opacity, 0.05 to 1.</param>
    public void SetOpacity(double opacity)
    {
        _context?.Settings.Set(OpacityKey, Math.Clamp(opacity, 0.05, 1).ToString(CultureInfo.InvariantCulture));
        Leave();
    }

    /// <inheritdoc />
    public object CreateConfigureView()
    {
        Slider slider = new() { Minimum = 0.05, Maximum = 1, Value = Opacity, Width = 240 };
        slider.ValueChanged += (_, e) => SetOpacity(e.NewValue);
        return new StackPanel { Spacing = 6, Children = { new Label { Content = GetFocusText.Get("Opacity"), Target = slider }, slider } };
    }

    private void OnEntered(object? sender, PointerEventArgs e) => Enter();

    private void OnExited(object? sender, PointerEventArgs e) => Leave();
}
