namespace IntoChat.Modules.Web
{
    public enum SearchProvider
    {
        Off = 0,
        Free = 1,
        Brave = 2,
        Searxng = 3,
    }

    public sealed class WebModuleOptions : IntoChat.Modules.Options.IModuleOptions
    {
        public SearchProvider Provider { get; set; } = SearchProvider.Off;
        public string? BraveApiKey { get; set; }
        public Uri? SearxngUrl { get; set; }
        public void Validate() { }
    }
}

namespace IntoChat.Modules.AI
{
    public sealed class AiRuntimeOptions : IntoChat.Modules.Options.IModuleOptions
    {
        public const string Section = "IntoChatOS:Modules:ai:Options";
        public bool EnableSensitiveTelemetry { get; set; }
        public string? DefaultModel { get; set; }
        public string? OllamaEndpoint { get; set; }
        public string? OpenAiApiKey { get; set; }
        public string? AnthropicApiKey { get; set; }
        public string? GeminiApiKey { get; set; }
        public void Validate() { }
    }

    public sealed class OllamaRuntimeOptions
    {
        public string? Endpoint { get; set; }
        public bool Enabled { get; set; }
        public List<string> Models { get; set; } = [];
    }

    public sealed class FoundryLocalRuntimeOptions
    {
        public string? Endpoint { get; set; }
        public bool Enabled { get; set; }
    }

    public sealed class LlamaCppRuntimeOptions
    {
        public string? Endpoint { get; set; }
        public bool Enabled { get; set; }
    }

    public sealed class AttachedRuntimeOptions
    {
        public string? Url { get; set; }
        public string? Endpoint { get; set; }
        public string? ApiKey { get; set; }
        public string? Kind { get; set; }
    }

    public sealed class DevicesOptions : IntoChat.Modules.Options.IModuleOptions
    {
        public bool Enabled { get; set; }
        public string? RootPath { get; set; }
        public bool AllowShell { get; set; }
        public List<string> Prefetch { get; set; } = [];
        public OllamaRuntimeOptions Ollama { get; set; } = new();
        public FoundryLocalRuntimeOptions FoundryLocal { get; set; } = new();
        public LlamaCppRuntimeOptions LlamaCpp { get; set; } = new();
        public Dictionary<string, AttachedRuntimeOptions> Attach { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public void Validate() { }
    }
}

namespace IntoChat.Data
{
    public sealed class PostgresHostingOptions
    {
        public bool Enabled { get; set; } = true;
        public string? DatabaseName { get; set; }
        public bool PersistentStorage { get; set; } = true;
        public string? Image { get; set; }
        public string? Tag { get; set; }
        public string? DataVolume { get; set; }
        public int? Port { get; set; }
    }

    public sealed class PostgresModuleOptions : IntoChat.Modules.Options.IModuleOptions
    {
        public const string Section = "IntoChatOS:Modules:postgres:Options";
        public string? ConnectionString { get; set; }
        public string ConnectionName { get; set; } = "intochat";
        public bool Managed { get; set; } = true;
        public PostgresHostingOptions Hosting { get; set; } = new();

        public static string DeriveDatabaseName(string brainName)
            => string.IsNullOrWhiteSpace(brainName) ? "intochat" : brainName.Trim().ToLowerInvariant();

        public PostgresModuleOptions WithPostgres(string connectionString)
        {
            ConnectionString = connectionString;
            Managed = false;
            return this;
        }

        public PostgresModuleOptions WithPostgres(Action<PostgresHostingOptions> configure)
        {
            ArgumentNullException.ThrowIfNull(configure);
            configure(Hosting);
            return this;
        }

        public void Validate() { }
    }
}
