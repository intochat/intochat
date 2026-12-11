using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Apps;

// Installs the boot set: every app in the shipped catalog, plus any ShippedApps root the catalog does not
// carry. A present app is left as it is.
public static partial class ShippedInstall
{
    public static async Task Missing(FeatureCatalog catalog, FeatureLoader loader, string brainId, Func<string, Task<AppSnapshot>> read,
        Action<Exception, string>? failed, CancellationToken ct, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(loader);
        ArgumentNullException.ThrowIfNull(read);
        var log = logger ?? NullLogger.Instance;
        foreach (var (publisher, name) in await catalog.BootSet())
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if ((await read(name).WaitAsync(ct)).Manifest.Title.Length > 0) { continue; }
                var bundle = await catalog.Find(publisher, name)
                    ?? throw new InvalidOperationException($"{publisher}/{name} is not in the catalog.");
                await loader.Load(brainId, name, bundle, new AppOrigin(publisher, new AppSource.Shipped(), name, bundle.Version), ct);
            }
            catch (Exception error) when (error is not OperationCanceledException && !ct.IsCancellationRequested)
            {
                LogInstallFailed(log, error, publisher, name);
                failed?.Invoke(error, $"{publisher}/{name}");
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed installing shipped app '{Publisher}/{Name}'.")]
    private static partial void LogInstallFailed(ILogger logger, Exception error, string publisher, string name);
}
