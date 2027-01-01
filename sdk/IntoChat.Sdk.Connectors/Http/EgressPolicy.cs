using System.Globalization;

namespace IntoChat.Sdk.Connectors.Http;

public enum EgressReach
{
    Public,
    LoopbackAllowed,
    FixedHosts,
    PrivateNetworkAllowed,
}

public sealed class EgressPolicy
{
    private EgressPolicy(EgressReach reach, IReadOnlyList<string> hosts)
    {
        Reach = reach;
        Hosts = hosts;
    }

    public static EgressPolicy Public { get; } = new(EgressReach.Public, []);

    public static EgressPolicy LoopbackAllowed { get; } = new(EgressReach.LoopbackAllowed, []);

    public static EgressPolicy PrivateNetworkAllowed { get; } = new(EgressReach.PrivateNetworkAllowed, []);

    public EgressReach Reach { get; }

    public IReadOnlyList<string> Hosts { get; }

    public static EgressPolicy FixedHosts(params string[] hosts)
    {
        ArgumentNullException.ThrowIfNull(hosts);
        if (hosts.Length == 0)
        {
            throw new ArgumentException("A fixed-hosts policy names at least one host.", nameof(hosts));
        }

        return new(EgressReach.FixedHosts, [.. hosts.Select(Exact).Distinct(StringComparer.Ordinal)]);
    }

    public bool Lists(string host)
    {
        ArgumentNullException.ThrowIfNull(host);
        var name = host.Trim('[', ']').TrimEnd('.');
        return Hosts.Contains(name, StringComparer.OrdinalIgnoreCase);
    }

    private static string Exact(string host)
    {
        var name = host?.Trim().TrimEnd('.') ?? string.Empty;
        if (name.Length == 0 || name.Contains('*', StringComparison.Ordinal) || System.Net.IPAddress.TryParse(name.Trim('[', ']'), out _)
            || name.Split('.').Length < 2 || name.Split('.').Any(label => label.Length == 0))
        {
            throw new ArgumentException($"A fixed host is one exact host name with at least two labels, never a wildcard or an address: '{host}'.", nameof(host));
        }

        try
        {
            return new IdnMapping().GetAscii(name).ToLowerInvariant();
        }
        catch (ArgumentException error)
        {
            throw new ArgumentException($"'{host}' is not a host name.", nameof(host), error);
        }
    }

    public bool ReachesLoopback(EgressHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return Reach is EgressReach.LoopbackAllowed or EgressReach.PrivateNetworkAllowed && host.LoopbackReachable;
    }

    public bool ReachesPrivateNetwork(EgressHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return Reach == EgressReach.PrivateNetworkAllowed && host.LoopbackReachable;
    }

    public override string ToString() => Reach == EgressReach.FixedHosts ? $"FixedHosts({string.Join(", ", Hosts)})" : Reach.ToString();
}

public sealed record EgressHost(bool LoopbackReachable)
{
    public static EgressHost Hosted { get; } = new(false);

    public static EgressHost OwnMachine { get; } = new(true);
}

public sealed record EgressDeclaration(string Name, EgressPolicy Policy);
