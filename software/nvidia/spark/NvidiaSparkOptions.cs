using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace Nvidia.Software.Spark;

public sealed class NvidiaSparkOptions
{
    public bool Enabled { get; set; } = true;

    public bool HostMode { get; set; }

    public Uri VllmEndpoint { get; set; } = new("http://127.0.0.1:8001");

    public Uri LlamaEndpoint { get; set; } = new("http://127.0.0.1:8002");

    public Uri PersonaPlexWsEndpoint { get; set; } = new("ws://192.168.100.2:8998");

    public string WorkerSshHost { get; set; } = "192.168.100.2";

    public string WorkerSshUser { get; set; } = "jeff";

    public string SdCliPath { get; set; } = "/home/jeff/sd-cpp/build/bin/sd-cli";

    public string FluxModelDir { get; set; } = "/data/models/flux";

    public string ComposeDir { get; set; } = "/home/jeff/spark";

    [Range(0, 86_400)]
    public int MuseIdleTimeoutSeconds { get; set; } = 300;

    [Range(1024, 131_072)]
    public int MaxModelLen { get; set; } = 12_288;

    public bool EnableLanDiscovery { get; set; } = true;

    [Range(1024, 65535)]
    public int DiscoveryPort { get; set; } = 41234;

    [Range(1024, 65535)]
    public int PublicPort { get; set; } = 8000;

    /// <summary>The host name or address that other devices reach this gateway at. Without it, no answer holds an address.</summary>
    public string? PublicHost { get; set; }

    /// <summary>What a person sees when a desktop finds this cluster.</summary>
    public string ClusterName { get; set; } = "IntoChat Spark";
}

internal sealed class NvidiaSparkOptionsValidator : IValidateOptions<NvidiaSparkOptions>
{
    public ValidateOptionsResult Validate(string? name, NvidiaSparkOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!options.VllmEndpoint.IsAbsoluteUri)
        {
            return ValidateOptionsResult.Fail("VllmEndpoint must be an absolute URI.");
        }

        if (!options.LlamaEndpoint.IsAbsoluteUri)
        {
            return ValidateOptionsResult.Fail("LlamaEndpoint must be an absolute URI.");
        }

        if (!options.PersonaPlexWsEndpoint.IsAbsoluteUri)
        {
            return ValidateOptionsResult.Fail("PersonaPlexWsEndpoint must be an absolute URI.");
        }

        if (options.DiscoveryPort is < 1024 or > 65535)
        {
            return ValidateOptionsResult.Fail("DiscoveryPort must be between 1024 and 65535.");
        }

        // The name travels in a discovery datagram.
        if (string.IsNullOrWhiteSpace(options.ClusterName) || options.ClusterName.Length > 64)
        {
            return ValidateOptionsResult.Fail("ClusterName must have 1 to 64 characters.");
        }

        return ValidateOptionsResult.Success;
    }
}
