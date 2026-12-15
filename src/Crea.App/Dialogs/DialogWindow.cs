using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Crea.App.Resources;
using Crea.Presentation.Dialogs;

namespace Crea.App.Dialogs;

/// <summary>
/// The window for every modal dialog: the dialog's body (a template chosen by its view model),
/// Cancel, and the accept button, which closes the window only when <see cref="DialogViewModel.AcceptAsync"/>
/// allows it. The simple subscription dialog adds "Advanced ...", the advanced search "Save Search"
/// and "Close" instead of Cancel.
/// </summary>
public sealed class DialogWindow : Window
{
    private readonly DialogViewModel _dialog;
    private bool _accepted;

    /// <summary>Creates the window.</summary>
    /// <param name="dialog">The dialog's logic.</param>
    public DialogWindow(DialogViewModel dialog)
    {
        _dialog = dialog ?? throw new ArgumentNullException(nameof(dialog));
        Title = dialog.Title;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        CanResize = dialog is SubscriptionPropertiesViewModel or SearchFolderViewModel or AdvancedSearchViewModel;

        ContentControl body = new() { Content = dialog, ContentTemplate = TemplateFor(dialog) };
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        switch (dialog)
        {
            case SimpleSubscriptionViewModel simple:
                Button advanced = new() { Content = AppText.Get("AdvancedButton") };
                advanced.Click += (_, _) =>
                {
                    simple.ChooseAdvanced();
                    Close();
                };
                buttons.Children.Add(advanced);
                break;
            case AdvancedSearchViewModel search:
                Button save = new() { Content = AppText.Get("SaveSearch") };
                save.Click += async (_, _) =>
                {
                    await search.SaveSearchAsync().ConfigureAwait(true);
                    Close();
                };
                buttons.Children.Add(save);
                break;
        }

        Button cancel = new() { Content = AppText.Get(dialog is AdvancedSearchViewModel ? "CloseSearch" : "Cancel"), IsCancel = true };
        cancel.Click += (_, _) => Close();
        Button accept = new() { Content = dialog.AcceptLabel, IsDefault = true, Classes = { "accent" } };
        accept.Click += async (_, _) =>
        {
            if (await _dialog.AcceptAsync().ConfigureAwait(true))
            {
                _accepted = true;
                Close();
            }
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(accept);

        DockPanel root = new() { Margin = new Thickness(16), LastChildFill = true };
        DockPanel.SetDock(buttons, Dock.Bottom);
        buttons.Margin = new Thickness(0, 16, 0, 0);
        root.Children.Add(buttons);
        root.Children.Add(body);
        Content = root;
        Opened += (_, _) => Prepare();
    }

    /// <summary>Shows the dialog over a window.</summary>
    /// <param name="owner">The window.</param>
    /// <returns>Whether it was accepted.</returns>
    public async Task<bool> ShowAsync(Window owner)
    {
        await ShowDialog(owner).ConfigureAwait(true);
        return _accepted;
    }

    private static IDataTemplate TemplateFor(DialogViewModel dialog)
    {
        string key = dialog switch
        {
            SimpleSubscriptionViewModel => "SimpleSubscription",
            SubscriptionPropertiesViewModel => "SubscriptionProperties",
            NameDialogViewModel => "NameDialog",
            NewsBinViewModel => "NewsBin",
            SearchFolderViewModel => "SearchFolder",
            AdvancedSearchViewModel => "AdvancedSearch",
            AuthViewModel => "Auth",
            SourceTypeChooserViewModel => "SourceTypeChooser",
            SourceAccountViewModel => "SourceAccount",
            OpmlSourceViewModel => "OpmlSource",
            _ => throw new ArgumentOutOfRangeException(nameof(dialog), dialog.GetType().Name, "No view for this dialog."),
        };
        return Application.Current?.TryFindResource(key, out object? template) == true && template is IDataTemplate found
            ? found
            : throw new InvalidOperationException($"The dialog template '{key}' is missing.");
    }

    /// <summary>Focuses the first field, opens the Source page for a new subscription, connects the file choosers.</summary>
    private void Prepare()
    {
        List<Control> controls = [.. this.GetVisualDescendants().OfType<Control>()];
        controls.FirstOrDefault(static control => control.Name == "FirstField")?.Focus();
        if (_dialog is SubscriptionPropertiesViewModel properties)
        {
            if (properties.IsNew && controls.OfType<TabControl>().FirstOrDefault() is TabControl tabs)
            {
                // liferea shows the Source page first for a new subscription.
                tabs.SelectedIndex = 1;
            }

            Connect(controls, "SelectSourceFile", path => properties.Source = path);
            Connect(controls, "SelectFilterFile", path => properties.Filter = path);
        }
    }

    private void Connect(IEnumerable<Control> controls, string name, Action<string> chosen)
    {
        if (controls.FirstOrDefault(control => control.Name == name) is not Button button)
        {
            return;
        }

        button.Click += async (_, _) =>
        {
            IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = AppText.Get("ChooseFile"), AllowMultiple = false }).ConfigureAwait(true);
            if (files.Count > 0 && files[0].TryGetLocalPath() is string path)
            {
                chosen(path);
            }
        };
    }
}
