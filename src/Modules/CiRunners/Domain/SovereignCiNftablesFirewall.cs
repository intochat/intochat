using System.Globalization;
using System.Net;
using System.Text;
using IntoChat.OS.Host.Execution;

namespace IntoChat.CiRunners;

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
        ValidateArgs(egressProxyIp, egressProxyPort, podInterfacePattern);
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
        ValidateArgs(egressProxyIp, egressProxyPort, podInterfacePattern);
        var sb = new StringBuilder();
        _ = sb.AppendLine($"table inet {TableName}").AppendLine($"delete table inet {TableName}").AppendLine($"table inet {TableName} {{");
        AppendInputChain(sb, egressProxyIp, egressProxyPort, podInterfacePattern);
        AppendForwardChain(sb, egressProxyIp, egressProxyPort, podInterfacePattern);
        _ = sb.AppendLine("}");
        return sb.ToString();
    }

    public async Task<bool> ApplyAsync(string rulesDirectory = "/run/intochat", CancellationToken ct = default)
    {
        if (!OperatingSystem.IsLinux()) { return false; }
        _ = Directory.CreateDirectory(rulesDirectory);
        var rulesPath = Path.Combine(rulesDirectory, "intochat-ci.nft");
        await File.WriteAllTextAsync(rulesPath, BuildRuleset(), ct).ConfigureAwait(false);
        var res = await _processes.RunAsync("nft", ["-f", rulesPath], AppContext.BaseDirectory, environment: null, ct).ConfigureAwait(false);
        return res.ExitCode == 0;
    }

    private static void ValidateArgs(string egressProxyIp, int egressProxyPort, string podInterfacePattern)
    {
        if (!IPAddress.TryParse(egressProxyIp, out var ip) || ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
        {
            throw new ArgumentException($"Invalid IPv4 egress proxy address '{egressProxyIp}'.", nameof(egressProxyIp));
        }

        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(egressProxyPort, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(egressProxyPort, 65535);
        ArgumentException.ThrowIfNullOrWhiteSpace(podInterfacePattern);
    }

    private static void AppendInputChain(StringBuilder sb, string egressIp, int egressPort, string iface)
        => _ = sb.AppendLine("    chain input {")
            .AppendLine("        type filter hook input priority filter; policy accept;")
            .AppendLine("        ct state established,related accept")
            .AppendLine(CultureInfo.InvariantCulture, $"        iifname \"{iface}\" ip daddr {egressIp} tcp dport {egressPort} accept")
            .AppendLine(CultureInfo.InvariantCulture, $"        iifname \"{iface}\" udp dport 53 ip daddr {egressIp} accept")
            .AppendLine(CultureInfo.InvariantCulture, $"        iifname \"{iface}\" drop")
            .AppendLine("    }")
            .AppendLine();

    private static void AppendForwardChain(StringBuilder sb, string egressIp, int egressPort, string iface)
        => _ = sb.AppendLine("    chain forward {")
            .AppendLine("        type filter hook forward priority filter; policy accept;")
            .AppendLine("        ct state established,related accept")
            .AppendLine(CultureInfo.InvariantCulture, $"        iifname \"{iface}\" ip daddr {egressIp} tcp dport {egressPort} accept")
            .AppendLine(CultureInfo.InvariantCulture, $"        iifname \"{iface}\" ip daddr {{ 10.0.0.0/8, 172.16.0.0/12, 192.168.0.0/16, 127.0.0.0/8, 169.254.0.0/16, 100.64.0.0/10 }} drop")
            .AppendLine(CultureInfo.InvariantCulture, $"        iifname \"{iface}\" ip6 daddr {{ ::1/128, fc00::/7, fe80::/10 }} drop")
            .AppendLine(CultureInfo.InvariantCulture, $"        iifname \"{iface}\" drop")
            .AppendLine("    }");
}
