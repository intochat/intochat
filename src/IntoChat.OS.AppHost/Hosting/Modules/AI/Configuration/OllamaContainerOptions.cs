using System.Globalization;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Modules.AI.Aspire.Hosting;

public sealed class OllamaContainerOptions
{
    public const string SectionName = "IntoChatOS:Ollama";

    public bool AutoContainer { get; set; } = true;
    public int? ContextLength { get; set; }
    public bool? FlashAttention { get; set; }
    public string? KvCacheType { get; set; }
    public string? KeepAlive { get; set; }
    public int? NumParallel { get; set; }

    public static OllamaContainerOptions Bind(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var options = new OllamaContainerOptions();
        configuration.GetSection(SectionName).Bind(options);
        return options;
    }

    internal IResourceBuilder<OllamaResource> ApplyTo(IResourceBuilder<OllamaResource> ollama)
    {
        ArgumentNullException.ThrowIfNull(ollama);
        if (ContextLength is > 0 and var contextLength)
        {
            ollama = ollama.WithEnvironment("OLLAMA_CONTEXT_LENGTH", contextLength.ToString(CultureInfo.InvariantCulture));
        }

        if (FlashAttention is { } flashAttention)
        {
            ollama = ollama.WithEnvironment("OLLAMA_FLASH_ATTENTION", flashAttention ? "1" : "0");
        }

        if (!string.IsNullOrWhiteSpace(KvCacheType))
        {
            ollama = ollama.WithEnvironment("OLLAMA_KV_CACHE_TYPE", KvCacheType.Trim());
        }

        if (!string.IsNullOrWhiteSpace(KeepAlive))
        {
            ollama = ollama.WithEnvironment("OLLAMA_KEEP_ALIVE", KeepAlive.Trim());
        }

        if (NumParallel is > 0 and var numParallel)
        {
            ollama = ollama.WithEnvironment("OLLAMA_NUM_PARALLEL", numParallel.ToString(CultureInfo.InvariantCulture));
        }

        return ollama;
    }
}
