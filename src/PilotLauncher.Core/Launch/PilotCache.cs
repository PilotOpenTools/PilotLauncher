using PilotLauncher.Core.Catalog;
using PilotLauncher.Core.Extensions;
using PilotLauncher.Core.Logging;

namespace PilotLauncher.Core.Launch;

/// <summary>
/// The local cache of Pilot in a Windows profile: <c>%LOCALAPPDATA%\ASCON\&lt;продукт&gt;\Databases</c> (local copies of the
/// databases) and <c>Storage</c> (files). A copy started under the current user shares this cache with the system version
/// and with every other version of the edition started the same way, and versions do not always read each other's cache.
/// Settings, logins (<c>Settings</c>, <c>%APPDATA%</c>) and extensions (<c>Development</c>) are not cache and are never touched.
/// </summary>
public sealed class PilotCache
{
    /// <summary>Folders of <c>%LOCALAPPDATA%\ASCON\&lt;продукт&gt;</c> that hold the cache, as seen on clients 26.x.</summary>
    public static readonly IReadOnlyList<string> CacheFolders = ["Databases", "Storage"];

    private readonly string _localAppData;

    /// <param name="localAppData"><c>%LOCALAPPDATA%</c> of the user whose cache it is.</param>
    public PilotCache(string localAppData) => _localAppData = localAppData;

    public string ProductFolder(Edition edition) => Path.Combine(_localAppData, "ASCON", edition.RegistryName);

    public IEnumerable<string> Folders(Edition edition) => CacheFolders.Select(f => Path.Combine(ProductFolder(edition), f));

    /// <summary>True when there is anything to clear: one of the cache folders exists and is not empty.</summary>
    public bool Exists(Edition edition) =>
        Folders(edition).Any(f => Directory.Exists(f) && Directory.EnumerateFileSystemEntries(f).Any());

    /// <summary>
    /// Clears the cache of the edition at once: the folders are only renamed to <c>&lt;папка&gt;.cleared-&lt;guid&gt;</c>, so Pilot
    /// can start right away with an empty cache; <see cref="DeleteMovedAsync"/> removes them afterwards (a large <c>Storage</c>
    /// holds tens of thousands of files and takes minutes to delete). Windows refuses the rename while Pilot keeps a file inside
    /// open, so a running client leaves the cache whole instead of half moved, and the error says to close it.
    /// </summary>
    /// <returns>The folders moved aside.</returns>
    /// <exception cref="IOException">Pilot of this edition is running (or another program holds the cache).</exception>
    public IReadOnlyList<string> MoveAside(Edition edition)
    {
        var parked = new List<string>();
        try
        {
            foreach (var folder in Folders(edition).Where(Directory.Exists))
            {
                var target = $"{folder}{MovedMarker}{Guid.NewGuid():N}";
                Directory.Move(folder, target);
                parked.Add(target);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // put back what was already moved: the cache stays as Pilot left it
            foreach (var target in parked)
                Directory.Move(target, target[..target.LastIndexOf(MovedMarker, StringComparison.Ordinal)]);
            throw new IOException(
                $"Кэш {edition.DisplayName} занят: закройте Pilot-{edition.DisplayName} (все версии этой редакции, запущенные в вашем профиле) и повторите.", ex);
        }

        return parked;
    }

    /// <summary>
    /// Deletes in the background every folder of the edition moved aside by <see cref="MoveAside"/>, also those left by an earlier
    /// launcher that was closed before it finished. A folder that cannot be deleted now is only logged and tried again next time.
    /// </summary>
    public Task DeleteMovedAsync(Edition edition, ILauncherLog log) => Task.Run(() =>
    {
        lock (DeleteLock)
        {
            var product = ProductFolder(edition);
            if (!Directory.Exists(product))
                return;
            foreach (var moved in Directory.EnumerateDirectories(product, $"*{MovedMarker}*").ToList())
            {
                try
                {
                    Junction.DeleteTree(moved);
                    log.Info($"Deleted the old Pilot cache {moved}.");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    log.Warn($"Could not delete the old Pilot cache {moved} yet: {ex.Message}");
                }
            }
        }
    });

    /// <summary>Moves the cache aside and waits until it is deleted.</summary>
    public void Clear(Edition edition, ILauncherLog log)
    {
        MoveAside(edition);
        DeleteMovedAsync(edition, log).GetAwaiter().GetResult();
    }

    private const string MovedMarker = ".cleared-";

    // two launches in a row must not delete the same folder at the same time
    private static readonly object DeleteLock = new();
}
