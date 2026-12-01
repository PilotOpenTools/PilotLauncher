using System.Windows;
using PilotLauncher.Core.Catalog;
using PilotLauncher.Core.Launch;

namespace PilotLauncher.App;

/// <summary>
/// Asked before a copy starts in the user's own profile: the Pilot cache of the edition there is shared with the system version
/// and the other copies, and may have been written by another version.
/// </summary>
public partial class ClearCacheDialog : Window
{
    public ClearCacheDialog(Edition edition, Version version, PilotCache cache)
    {
        InitializeComponent();
        Question.Text = $"Очистить кэш Pilot-{edition.DisplayName} перед запуском?";
        Explanation.Text =
            $"{edition.DisplayName} {version} запустится в вашем профиле, без прав администратора. Кэш Pilot-{edition.DisplayName} " +
            "в этом профиле общий с установленной в системе версией и другими версиями этой редакции, запущенными так же. " +
            "Кэш другой версии может мешать работе.";
        Folders.Text = string.Join(Environment.NewLine, cache.Folders(edition));
    }

    /// <summary>True: clear the cache; false: start with it as it is; null: do not start.</summary>
    public bool? Answer { get; private set; }

    /// <returns>True: clear the cache; false: start with it as it is; null: do not start.</returns>
    public static bool? Ask(Window? owner, Edition edition, Version version, PilotCache cache)
    {
        // the shortcut mode (--launch) has no running App: create one only for the theme, without the main window and tray
        if (Application.Current is null)
            new App { DialogsOnly = true }.InitializeComponent();
        var dialog = new ClearCacheDialog(edition, version, cache);
        if (owner is not null)
            dialog.Owner = owner;
        else
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        return dialog.ShowDialog() == true ? dialog.Answer : null;
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        Answer = true;
        DialogResult = true;
    }

    private void Keep_Click(object sender, RoutedEventArgs e)
    {
        Answer = false;
        DialogResult = true;
    }
}
