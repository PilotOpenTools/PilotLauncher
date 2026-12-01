using PilotLauncher.Core.Catalog;
using PilotLauncher.Core.Extensions;
using PilotLauncher.Core.Install;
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
    private readonly IClientProcesses _clients;
    private readonly Action<string, string> _move;

    /// <param name="localAppData"><c>%LOCALAPPDATA%</c> of the user whose cache it is.</param>
    /// <param name="clients">Running clients: the cache is not cleared while any client of the edition runs.</param>
    /// <param name="move">Renames a folder: <see cref="Directory.Move"/> unless a test makes a rename fail.</param>
    public PilotCache(string localAppData, IClientProcesses clients, Action<string, string>? move = null)
    {
        _localAppData = localAppData;
        _clients = clients;
        _move = move ?? Directory.Move;
    }

    public string ProductFolder(Edition edition) => Path.Combine(_localAppData, "ASCON", edition.RegistryName);

    public IEnumerable<string> Folders(Edition edition) => CacheFolders.Select(f => Path.Combine(ProductFolder(edition), f));

    /// <summary>True when there is anything to clear: one of the cache folders exists and is not empty.</summary>
    public bool Exists(Edition edition) =>
        Folders(edition).Any(f => Directory.Exists(f) && Directory.EnumerateFileSystemEntries(f).Any());

    /// <summary>
    /// Clears the cache of the edition at once: the folders are only renamed, so Pilot can start right away with an empty cache;
    /// <see cref="DeleteMovedAsync"/> removes them afterwards (a large <c>Storage</c> holds tens of thousands of files and takes
    /// minutes to delete).
    /// <para>
    /// Nothing is moved while a client of the edition runs, under any user (copies in separate profiles too): a running Pilot does
    /// not have to keep a file of its cache open all the time, so the refused rename of a busy folder is only the second guard.
    /// </para>
    /// <para>
    /// The folders are gathered in <c>Cache.clearing-&lt;guid&gt;</c>, and one rename of it to <c>Cache.cleared-&lt;guid&gt;</c>
    /// then allows the deletion of all of them or of none. Only <c>.cleared-</c> is ever deleted. When anything fails, the folders
    /// go back and the call throws. What cannot go back (or a clear cut short by closing the launcher) stays in <c>.clearing-</c>
    /// for good: moving it into the cache later could swap the cache under a starting Pilot or undo the next clear.
    /// </para>
    /// </summary>
    /// <returns>The folders moved aside.</returns>
    /// <exception cref="IOException">Pilot of this edition is running, or the cache could not be moved aside.</exception>
    public IReadOnlyList<string> MoveAside(Edition edition)
    {
        if (_clients.IsRunning(edition))
            throw new IOException(Busy(edition));

        var folders = Folders(edition).Where(Directory.Exists).ToList();
        if (folders.Count == 0)
            return [];

        var id = Guid.NewGuid().ToString("N");
        var clearing = Path.Combine(ProductFolder(edition), $"Cache{MovingMarker}{id}");
        var cleared = Path.Combine(ProductFolder(edition), $"Cache{MovedMarker}{id}");
        try
        {
            Directory.CreateDirectory(clearing);
            foreach (var folder in folders)
                _move(folder, Path.Combine(clearing, Path.GetFileName(folder)));
            _move(clearing, cleared);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new IOException(PutBack(edition, clearing)
                ? Busy(edition)
                : $"Не удалось очистить кэш Pilot-{edition.DisplayName}, и вернуть на место всё перенесённое тоже не получилось. " +
                  $"Остаток лежит в {clearing}: лаунчер его не удаляет и сам обратно не переносит. " +
                  "Если эти данные нужны, закройте Pilot и верните папки оттуда вручную.", ex);
        }

        return folders.Select(f => Path.Combine(cleared, Path.GetFileName(f))).ToList();
    }

    private static string Busy(Edition edition) =>
        $"Pilot-{edition.DisplayName} запущен или другая программа держит файлы кэша: закройте все окна Pilot " +
        "(и версий этой редакции в отдельных профилях) и повторите. Кэш не тронут.";

    /// <summary>True when everything went back and the emptied folder is gone.</summary>
    private bool PutBack(Edition edition, string clearing)
    {
        if (!Directory.Exists(clearing))
            return true;
        var complete = true;
        foreach (var folder in Folders(edition))
        {
            var parked = Path.Combine(clearing, Path.GetFileName(folder));
            if (!Directory.Exists(parked))
                continue;
            try
            {
                // refused when the folder is busy, or when Pilot has made a new one under this name
                _move(parked, folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                complete = false;
            }
        }

        try
        {
            // not recursive: Windows refuses while anything is still inside, so nothing can be lost here
            Directory.Delete(clearing);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            complete = false;
        }

        return complete;
    }

    /// <summary>
    /// Deletes in the background the folders of the edition that a clear moved aside (<c>.cleared-</c>), also those left by an
    /// earlier launcher that was closed before it finished. Nothing else is deleted or moved; a <c>.clearing-</c> folder is only
    /// reported in the log. Failures are only logged.
    /// </summary>
    public Task DeleteMovedAsync(Edition edition, ILauncherLog log) => Task.Run(() =>
    {
        lock (DeleteLock)
        {
            var product = ProductFolder(edition);
            if (!Directory.Exists(product))
                return;
            foreach (var left in Directory.EnumerateDirectories(product, $"*{MovingMarker}*"))
                log.Warn($"An unfinished clear left {left}. It is neither deleted nor moved back.");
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

    private const string MovingMarker = ".clearing-";
    private const string MovedMarker = ".cleared-";

    // two launches in a row must not delete the same folder at the same time
    private static readonly object DeleteLock = new();
}
