using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Crea.App.Resources;
using Crea.Presentation;

namespace Crea.App.Dialogs;

/// <summary>A small modal dialog: a question with Cancel and an accept button (and optionally "Do not ask again"), or a message with Close.</summary>
public sealed class MessageDialog : Window
{
    private readonly CheckBox? _dontAsk;
    private bool _accepted;

    private MessageDialog(string title, string message, string? acceptLabel, bool offerDontAskAgain)
    {
        Title = title;
        SizeToContent = SizeToContent.WidthAndHeight;
        MaxWidth = 560;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        StackPanel content = new() { Margin = new Thickness(20), Spacing = 16 };
        content.Children.Add(new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 520 });
        if (offerDontAskAgain)
        {
            _dontAsk = new CheckBox { Content = AppText.Get("DontAskAgain") };
            content.Children.Add(_dontAsk);
        }

        StackPanel buttons = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        if (acceptLabel is null)
        {
            Button close = new() { Content = AppText.Get("Close"), IsDefault = true, IsCancel = true };
            close.Click += (_, _) => Close();
            buttons.Children.Add(close);
        }
        else
        {
            Button cancel = new() { Content = AppText.Get("Cancel"), IsCancel = true };
            cancel.Click += (_, _) => Close();
            Button accept = new() { Content = acceptLabel, IsDefault = true, Classes = { "accent" } };
            accept.Click += (_, _) =>
            {
                _accepted = true;
                Close();
            };
            buttons.Children.Add(cancel);
            buttons.Children.Add(accept);
        }

        content.Children.Add(buttons);
        Content = content;
    }

    /// <summary>Asks a question.</summary>
    /// <param name="owner">The parent window.</param>
    /// <param name="request">The question.</param>
    /// <returns>The answer.</returns>
    public static async Task<ConfirmResult> ConfirmAsync(Window owner, ConfirmRequest request)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(request);
        MessageDialog dialog = new(request.Title, request.Message, request.AcceptLabel, request.OfferDontAskAgain);
        await dialog.ShowDialog(owner).ConfigureAwait(true);
        return new ConfirmResult(dialog._accepted, dialog._dontAsk?.IsChecked == true);
    }

    /// <summary>Shows a message.</summary>
    /// <param name="owner">The parent window.</param>
    /// <param name="title">The title.</param>
    /// <param name="message">The message.</param>
    /// <returns>Completes when closed.</returns>
    public static Task ShowAsync(Window owner, string title, string message)
    {
        ArgumentNullException.ThrowIfNull(owner);
        return new MessageDialog(title, message, acceptLabel: null, offerDontAskAgain: false).ShowDialog(owner);
    }
}
