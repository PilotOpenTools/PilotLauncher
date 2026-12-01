using PilotLauncher.Core.Catalog;
using PilotLauncher.Core.Extensions;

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
    /// Deletes the cache of the edition. Each folder is first renamed: Windows refuses that while Pilot keeps a file inside open,
    /// so a running client leaves the cache whole instead of half deleted, and the error says to close it.
    /// </summary>
    /// <exception cref="IOException">Pilot of this edition is running (or another program holds the cache).</exception>
    public void Clear(Edition edition)
    {
        var parked = new List<string>();
        try
        {
            foreach (var folder in Folders(edition).Where(Directory.Exists))
            {
                var target = $"{folder}.cleared-{Guid.NewGuid():N}";
                Directory.Move(folder, target);
                parked.Add(target);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // put back what was already moved: the cache stays as Pilot left it
            foreach (var target in parked)
                Directory.Move(target, target[..target.LastIndexOf(".cleared-", StringComparison.Ordinal)]);
            throw new IOException(
                $"Кэш {edition.DisplayName} занят: закройте Pilot-{edition.DisplayName} (все версии этой редакции, запущенные в вашем профиле) и повторите.", ex);
        }

        foreach (var target in parked)
            Junction.DeleteTree(target);
    }

    /// <summary>Leftovers of a clear that was interrupted after the rename (e.g. the launcher was closed); removed quietly.</summary>
    public void DeleteLeftovers(Edition edition)
    {
        var product = ProductFolder(edition);
        if (!Directory.Exists(product))
            return;
        foreach (var leftover in Directory.EnumerateDirectories(product, "*.cleared-*"))
        {
            try
            {
                Junction.DeleteTree(leftover);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // tried again next time
            }
        }
    }
}
