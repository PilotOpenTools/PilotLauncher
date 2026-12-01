using System.Windows;
using PilotLauncher.Core.Catalog;
using PilotLauncher.Core.Launch;

namespace PilotLauncher.App;

/// <summary>
/// Asked before a copy starts in the user's own profile: the Pilot cache of the edition there is shared with the system version
/// and the other copies, and may have been written by another version.
/// </summary>
public static class ClearCacheQuestion
{
    /// <returns>True: clear the cache; false: start with it as it is; null: do not start.</returns>
    public static bool? Ask(Window? owner, Edition edition, Version version, PilotCache cache)
    {
        var text =
            $"{edition.DisplayName} {version} запустится в вашем профиле, без прав администратора. " +
            $"Кэш Pilot-{edition.DisplayName} в этом профиле общий с установленной в системе версией и другими версиями этой редакции, " +
            "запущенными так же. Кэш другой версии может мешать работе.\n\n" +
            $"Очистить кэш перед запуском?\n{string.Join("\n", cache.Folders(edition))}\n\n" +
            "Удаляется только локальная копия данных баз и файлов, Pilot загрузит её с сервера заново. Настройки, подключения, логины и расширения остаются. " +
            "Изменения, которые ещё не отправлены на сервер, будут потеряны. Pilot этой редакции должен быть закрыт.\n\n" +
            "Да: очистить и запустить. Нет: запустить без очистки. Отмена: не запускать.";
        const string caption = "Очистить кэш Pilot?";
        var answer = owner is null
            ? MessageBox.Show(text, caption, MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.No)
            : MessageBox.Show(owner, text, caption, MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.No);
        return answer switch
        {
            MessageBoxResult.Yes => true,
            MessageBoxResult.No => false,
            _ => null,
        };
    }
}
