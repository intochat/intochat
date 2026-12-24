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
