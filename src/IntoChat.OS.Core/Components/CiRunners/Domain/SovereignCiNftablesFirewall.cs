using System.Globalization;
using System.Net;
using System.Text;
using IntoChat.OS.Host.Execution;

namespace IntoChat.CiRunners;

/// <summary>
/// Generates and applies the Sovereign Bare-Metal (<c>linux-6.12-sovereign</c>) <c>nftables</c> ruleset
/// (<c>table inet intochat_ci</c>) confining ephemeral <c>cipod-*</c> <c>/29</c> bridge interfaces strictly
/// to the local <c>ci-egress</c> proxy on <c>:3128</c> while dropping all RFC1918, link-local, loopback,
/// WireGuard Mesh (<c>:7443</c>), and host LAN lateral traffic.
/// </summary>
public sealed class SovereignCiNftablesFirewall
{
    public const string TableName = "intochat_ci";
    public const string DefaultPodInterfaceWildcard = "cipod-*";
    public const string DefaultEgressProxyIp = "10.203.0.1";
    public const int DefaultEgressProxyPort = 3128;

    private readonly IProcessRunner _processes;
    private readonly string _egressProxyIp;
    private readonly int _egressProxyPort;
    private readonly string _podInterfacePattern;

    public SovereignCiNftablesFirewall(
        IProcessRunner? processes = null,
        string egressProxyIp = DefaultEgressProxyIp,
        int egressProxyPort = DefaultEgressProxyPort,
        string podInterfacePattern = DefaultPodInterfaceWildcard)
    {
        if (!IPAddress.TryParse(egressProxyIp, out var parsedIp) || parsedIp.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
        {
            throw new ArgumentException($"Egress proxy IP must be a valid IPv4 literal, got '{egressProxyIp}'.", nameof(egressProxyIp));
        }

        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(egressProxyPort, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(egressProxyPort, 65535);
        ArgumentException.ThrowIfNullOrWhiteSpace(podInterfacePattern);

        _processes = processes ?? new SystemProcessRunner();
        _egressProxyIp = egressProxyIp.Trim();
        _egressProxyPort = egressProxyPort;
        _podInterfacePattern = podInterfacePattern.Trim();
    }

    public string BuildRuleset() => GenerateRuleset(_egressProxyIp, _egressProxyPort, _podInterfacePattern);

    public static string GenerateRuleset(
        string egressProxyIp = DefaultEgressProxyIp,
        int egressProxyPort = DefaultEgressProxyPort,
        string podInterfacePattern = DefaultPodInterfaceWildcard)
    {
        if (!IPAddress.TryParse(egressProxyIp, out var ip) || ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
        {
            throw new ArgumentException($"Invalid IPv4 egress proxy address '{egressProxyIp}'.", nameof(egressProxyIp));
        }

        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(egressProxyPort, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(egressProxyPort, 65535);
        ArgumentException.ThrowIfNullOrWhiteSpace(podInterfacePattern);

        var sb = new StringBuilder();
        sb.AppendLine($"table inet {TableName}");
        sb.AppendLine($"delete table inet {TableName}");
        sb.AppendLine($"table inet {TableName} {{");
        sb.AppendLine("    chain input {");
        sb.AppendLine("        type filter hook input priority filter; policy accept;");
        sb.AppendLine("        ct state established,related accept");
        sb.AppendLine(CultureInfo.InvariantCulture, $"        iifname \"{podInterfacePattern}\" ip daddr {egressProxyIp} tcp dport {egressProxyPort} accept");
        sb.AppendLine(CultureInfo.InvariantCulture, $"        iifname \"{podInterfacePattern}\" udp dport 53 ip daddr {egressProxyIp} accept");
        sb.AppendLine(CultureInfo.InvariantCulture, $"        iifname \"{podInterfacePattern}\" drop");
        sb.AppendLine("    }");
        sb.AppendLine();
        sb.AppendLine("    chain forward {");
        sb.AppendLine("        type filter hook forward priority filter; policy accept;");
        sb.AppendLine("        ct state established,related accept");
        sb.AppendLine(CultureInfo.InvariantCulture, $"        iifname \"{podInterfacePattern}\" ip daddr {egressProxyIp} tcp dport {egressProxyPort} accept");
        sb.AppendLine(CultureInfo.InvariantCulture, $"        iifname \"{podInterfacePattern}\" ip daddr {{ 10.0.0.0/8, 172.16.0.0/12, 192.168.0.0/16, 127.0.0.0/8, 169.254.0.0/16, 100.64.0.0/10 }} drop");
        sb.AppendLine(CultureInfo.InvariantCulture, $"        iifname \"{podInterfacePattern}\" ip6 daddr {{ ::1/128, fc00::/7, fe80::/10 }} drop");
        sb.AppendLine(CultureInfo.InvariantCulture, $"        iifname \"{podInterfacePattern}\" drop");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        return sb.ToString();
    }

    public async Task<bool> ApplyAsync(string rulesDirectory = "/run/intochat", CancellationToken ct = default)
    {
        if (!OperatingSystem.IsLinux())
        {
            return false;
        }

        Directory.CreateDirectory(rulesDirectory);
        var rulesPath = Path.Combine(rulesDirectory, "intochat-ci.nft");
        await File.WriteAllTextAsync(rulesPath, BuildRuleset(), ct).ConfigureAwait(false);

        var res = await _processes.RunAsync("nft", ["-f", rulesPath], AppContext.BaseDirectory, environment: null, ct).ConfigureAwait(false);
        return res.ExitCode == 0;
    }
}
