using Microsoft.Extensions.Logging;

namespace Nvidia.Software.Spark.Internal;

/// <summary>
/// The cluster's random id. It is made once and kept in the kernel's home, so a desktop knows the cluster again after a new
/// address, a new name or a new build. A kernel that keeps nothing (no home directory) has an id for as long as it runs.
/// </summary>
internal sealed class SparkClusterIdentity(string? homeDirectory, ILogger<SparkClusterIdentity>? logger = null)
{
    public const string FileName = "spark-cluster-id";

    private readonly Lazy<string?> _id = new(() => ReadOrMake(homeDirectory, logger));

    /// <summary>Null when the home cannot be read or written. An id that changed at each start would look like another cluster.</summary>
    public string? Id => _id.Value;

    private static string? ReadOrMake(string? home, ILogger? logger)
    {
        if (home is null) { return Guid.NewGuid().ToString("N"); }

        var path = Path.Combine(home, FileName);
        try
        {
            if (File.Exists(path))
            {
                if (Guid.TryParseExact(File.ReadAllText(path).Trim(), "N", out var kept)) { return kept.ToString("N"); }
                logger?.LogWarning("The cluster id in {Path} is damaged. The cluster gets a new one.", path);
            }

            Directory.CreateDirectory(home);
            var made = Guid.NewGuid().ToString("N");
            var partial = $"{path}.tmp";
            File.WriteAllText(partial, made);
            File.Move(partial, path, overwrite: true);
            return made;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger?.LogWarning(ex, "The cluster has no id. {Path} cannot be read or written.", path);
            return null;
        }
    }
}
