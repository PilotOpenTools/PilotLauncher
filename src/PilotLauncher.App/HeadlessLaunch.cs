using System.Windows;
using PilotLauncher.Core.Catalog;

namespace PilotLauncher.App;

/// <summary><c>PilotLauncher.exe --launch &lt;EditionId&gt; &lt;version&gt;</c>: what the desktop shortcuts run.</summary>
public static class HeadlessLaunch
{
    public static int Run(string[] args)
    {
        AppServices? services = null;
        try
        {
            if (args.Length != 2 || !Enum.TryParse<EditionId>(args[0], out var editionId) || !Version.TryParse(args[1], out var version))
                throw new ArgumentException("Usage: --launch <IceEnterprise|Ice|Bim|Ecm|MyAdmin> <version>");

            services = AppServices.Create();
            var entry = services.Library.Build([]).FirstOrDefault(e => e.Edition.Id == editionId && e.Version == version)
                        ?? throw new InvalidOperationException(
                            $"{Editions.Get(editionId).DisplayName} {version} is not installed any more. Open Pilot Launcher to download it again.");

            Core.Launch.RunningClient client;
            Task? deleteOldCache = null;
            if (entry.System is { } system)
            {
                client = services.Launch.LaunchSystem(system);
            }
            else if (services.Settings.RunWithoutAdmin)
            {
                if (services.Cache.Exists(entry.Edition))
                {
                    var clear = ClearCacheDialog.Ask(null, entry.Edition, entry.Version, services.Cache);
                    if (clear is null)
                        return 0;
                    if (clear == true)
                        services.Cache.MoveAside(entry.Edition);
                }

                client = services.Launch.LaunchAsCurrentUser(entry.Stored!);
                deleteOldCache = services.Cache.DeleteMovedAsync(entry.Edition, services.Log);
            }
            else
            {
                client = services.Launch.LaunchIsolatedAsync(entry.Stored!, CancellationToken.None).GetAwaiter().GetResult();
            }

            // stay alive while the client runs: the title label is kept up to date by this process
            client.Process.WaitForExit();
            // the old cache may take longer to delete than the client ran; what is left is deleted at the next start
            deleteOldCache?.Wait(TimeSpan.FromMinutes(1));
            return 0;
        }
        catch (Exception ex)
        {
            services?.Log.Error("--launch failed", ex);
            MessageBox.Show(ex.Message, "Pilot Launcher", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
    }
}
