using IntoChat.OS.Modules.Options;

namespace IntoChat.OS.Modules.ClickHouse;

public sealed class ClickHouseModuleOptions : IModuleOptions
{
    public string? Provider { get; set; } = ClickHouseHosting.DriverProviderName;
    public string ConnectionName { get; set; } = "clickhouse";
    public string DatabaseName { get; set; } = "intochat_os";
    public ClickHouseResourceOptions Hosting { get; set; } = new();

    public ClickHouseModuleOptions WithClickHouse(Action<ClickHouseResourceOptions>? configure = null)
    {
        Provider = ClickHouseHosting.DriverProviderName;
        Hosting.Enabled = true;
        configure?.Invoke(Hosting);
        return this;
    }

    public void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ConnectionName);
        ArgumentException.ThrowIfNullOrWhiteSpace(DatabaseName);
        if (!string.Equals(Provider, ClickHouseHosting.DriverProviderName, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("ClickHouse requires the ClickHouse provider.");
        }

        ArgumentNullException.ThrowIfNull(Hosting);
        if (Hosting.Seeds.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("ClickHouse seed names must not be blank.");
        }
    }
}

public sealed class ClickHouseResourceOptions
{
    public bool Enabled { get; set; }
    public bool PersistentStorage { get; set; } = true;
    public bool AlwaysRunInitScripts { get; set; }
    public List<string> Seeds { get; set; } = [];

    public ClickHouseResourceOptions WithSeed(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!Seeds.Contains(name, StringComparer.Ordinal))
        {
            Seeds.Add(name);
        }

        return this;
    }
}
