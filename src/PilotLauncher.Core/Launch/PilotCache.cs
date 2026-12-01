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

    /// <param name="localAppData"><c>%LOCALAPPDATA%</c> of the user whose cache it is.</param>
    /// <param name="clients">Running clients: the cache is not cleared while any client of the edition runs.</param>
    public PilotCache(string localAppData, IClientProcesses clients)
    {
        _localAppData = localAppData;
        _clients = clients;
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
    /// Two steps: every folder is first renamed to <c>&lt;папка&gt;.clearing-&lt;guid&gt;</c>, and only when all of them moved, to
    /// <c>.cleared-</c>. Only <c>.cleared-</c> folders are ever deleted, so a folder that could not be put back after a failure
    /// stays <c>.clearing-</c> and is restored later (<see cref="DeleteMovedAsync"/>), never deleted without the user's yes.
    /// </para>
    /// </summary>
    /// <returns>The folders moved aside.</returns>
    /// <exception cref="IOException">Pilot of this edition is running (or another program holds the cache).</exception>
    public IReadOnlyList<string> MoveAside(Edition edition)
    {
        if (_clients.IsRunning(edition))
            throw new IOException(Busy(edition));

        var moving = new List<(string Folder, string Target)>();
        try
        {
            foreach (var folder in Folders(edition).Where(Directory.Exists))
            {
                var target = $"{folder}{MovingMarker}{Guid.NewGuid():N}";
                Directory.Move(folder, target);
                moving.Add((folder, target));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // put back what was already moved: the cache stays as Pilot left it
            foreach (var (folder, target) in moving)
                TryRestore(target, folder);
            throw new IOException(Busy(edition), ex);
        }

        var parked = new List<string>();
        foreach (var (folder, target) in moving)
        {
            var cleared = $"{folder}{MovedMarker}{Guid.NewGuid():N}";
            try
            {
                Directory.Move(target, cleared);
                parked.Add(cleared);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // the cache is cleared all the same (the folder is no longer where Pilot looks); it is just not deleted
                parked.Add(target);
            }
        }

        return parked;
    }

    private static string Busy(Edition edition) =>
        $"Pilot-{edition.DisplayName} запущен: закройте все его окна (и версии этой редакции в отдельных профилях) и повторите. Кэш не тронут.";

    private static void TryRestore(string moved, string folder)
    {
        try
        {
            if (!Directory.Exists(folder))
                Directory.Move(moved, folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // left as .clearing-: restored by DeleteMovedAsync, never deleted
        }
    }

    /// <summary>
    /// Deletes in the background the folders of the edition that a clear moved aside (<c>.cleared-</c>), also those left by an
    /// earlier launcher that was closed before it finished. A <c>.clearing-</c> folder (a clear that failed and could not be put
    /// back) is restored under its name when that name is free, and otherwise kept. Failures are only logged.
    /// </summary>
    public Task DeleteMovedAsync(Edition edition, ILauncherLog log) => Task.Run(() =>
    {
        lock (DeleteLock)
        {
            var product = ProductFolder(edition);
            if (!Directory.Exists(product))
                return;
            foreach (var moving in Directory.EnumerateDirectories(product, $"*{MovingMarker}*").ToList())
            {
                var folder = moving[..moving.LastIndexOf(MovingMarker, StringComparison.Ordinal)];
                TryRestore(moving, folder);
                if (Directory.Exists(moving))
                    log.Warn($"Pilot cache {moving} was moved by a failed clear and is kept: {folder} exists again. Nothing is deleted.");
                else
                    log.Info($"Restored the Pilot cache {folder} after a failed clear.");
            }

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
