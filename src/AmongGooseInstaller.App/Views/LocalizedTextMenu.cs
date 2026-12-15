using AmongGooseInstaller.Core.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Styling;

namespace AmongGooseInstaller.App.Views;

/// <summary>
/// Context menu for read-only text boxes in the chosen language ("Kopieren" / "Copy" and "Alles markieren" / "Select all")
/// instead of the Fluent menu, which is always English ("Cut/Copy/Paste"). Usage: <c>v:LocalizedTextMenu.IsEnabled="True"</c>.
/// </summary>
public static class LocalizedTextMenu
{
    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<TextBox, bool>("IsEnabled", typeof(LocalizedTextMenu));

    static LocalizedTextMenu() =>
        IsEnabledProperty.Changed.AddClassHandler<TextBox>((box, e) =>
        {
            if (e.NewValue is true) Attach(box);
        });

    public static bool GetIsEnabled(TextBox box) => box.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(TextBox box, bool value) => box.SetValue(IsEnabledProperty, value);

    private static void Attach(TextBox box)
    {
        var copy = new MenuItem { Header = Strings.Menu_Copy };
        var all = new MenuItem { Header = Strings.Menu_SelectAll };
        copy.Click += (_, _) => box.Copy();
        all.Click += (_, _) => box.SelectAll();
        var menu = new ContextMenu { Items = { copy, all } };
        if (Conv.FindResource("DarkMenu") is ControlTheme menuTheme) menu.Theme = menuTheme;
        if (Conv.FindResource("DarkMenuItem") is ControlTheme itemTheme)
        {
            copy.Theme = itemTheme;
            all.Theme = itemTheme;
        }
        // "Copy" only with a selection, like the Windows menu
        menu.Opening += (_, _) => copy.IsEnabled = box.SelectionStart != box.SelectionEnd;
        // The English Fluent menu hangs on the text box as ContextFlyout
        box.ContextFlyout = null;
        box.ContextMenu = menu;
    }
}
