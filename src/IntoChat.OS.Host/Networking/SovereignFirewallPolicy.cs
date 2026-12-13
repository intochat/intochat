using System.Globalization;
using System.Text;

namespace IntoChat.OS.Host.Networking;

public sealed record FirewallParameters(
    int WireGuardUdpListenPort,
    int MeshMtlsTcpPort = 7443,
    uint KernelUid = 0,
    uint ShellUid = 1001,
    uint SandboxUid = 1002,
    uint GpuJailUid = 1003,
    string MeshWireGuardInterface = "wg-mesh0",
    string PersonalWireGuardInterface = "wg-personal0",
    string GpuHostVethInterface = "veth-gpu0");

public interface INftablesLoader
{
    void LoadAtomicRuleset(string rulesetText);
}

/// <summary>
/// Default-DROP host <c>nftables</c> policy loaded by <c>PID 1</c> strictly BEFORE any physical NIC transitions to <c>IFF_UP</c> (#943):
/// <list type="bullet">
/// <item>Inbound WAN (<c>wlan0</c>/<c>eth0</c>): default <c>drop</c>; accepts only <c>lo</c>, <c>established,related</c>, and the outer WireGuard UDP port (zero SSH <c>:22</c>, zero mDNS <c>:5353</c>, zero LLMNR/NetBIOS, zero <c>:5080</c>).</item>
/// <item>Inbound <c>wg-mesh0</c> / <c>wg-personal0</c>: accepts ONLY <c>tcp dport 7443</c> (and <c>wg-personal0</c> PAIR cluster port <c>11434</c>), dropping all other ports and ICMP timestamp probes.</item>
/// <item>Forward: default <c>drop</c>; explicitly drops <c>iifname "veth-gpu0" oifname != "wg-personal0"</c> so GPU jail packets can NEVER forward to WAN.</item>
/// <item>Outbound: default <c>drop</c>; drops non-loopback packets from <c>ShellUid</c>, <c>SandboxUid</c>, and <c>GpuJailUid</c>; permits outbound traffic only for <c>KernelUid</c>.</item>
/// </list>
/// </summary>
public static class SovereignFirewallPolicy
{
    public static string RenderAtomicNftablesRuleset(FirewallParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(parameters.WireGuardUdpListenPort, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(parameters.WireGuardUdpListenPort, 65535);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(parameters.MeshMtlsTcpPort, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(parameters.MeshMtlsTcpPort, 65535);
        ArgumentException.ThrowIfNullOrWhiteSpace(parameters.MeshWireGuardInterface);
        ArgumentException.ThrowIfNullOrWhiteSpace(parameters.PersonalWireGuardInterface);
        ArgumentException.ThrowIfNullOrWhiteSpace(parameters.GpuHostVethInterface);

        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder(1536);
        sb.Append("flush ruleset\n\n");
        sb.Append("table inet sovereign {\n");

        // 1. INPUT chain (default DROP)
        sb.Append("  chain input {\n");
        sb.Append("    type filter hook input priority 0; policy drop;\n");
        sb.Append("    iif \"lo\" accept\n");
        sb.Append("    ct state invalid drop\n");
        sb.Append("    ct state { established, related } accept\n");
        sb.Append("    ip protocol icmp icmp type { timestamp-request, timestamp-reply, address-mask-request, address-mask-reply } drop\n");
        sb.Append("    udp dport { 5353, 5355, 137, 138 } drop\n");
        sb.Append("    tcp dport { 22, 5080, 5355, 139, 445 } drop\n");
        sb.Append(string.Create(inv, $"    iifname \"{parameters.GpuHostVethInterface}\" drop\n"));
        sb.Append(string.Create(inv, $"    iifname \"{parameters.MeshWireGuardInterface}\" tcp dport {parameters.MeshMtlsTcpPort} accept\n"));
        sb.Append(string.Create(inv, $"    iifname \"{parameters.MeshWireGuardInterface}\" drop\n"));
        sb.Append(string.Create(inv, $"    iifname \"{parameters.PersonalWireGuardInterface}\" tcp dport {{ {parameters.MeshMtlsTcpPort}, 11434 }} accept\n"));
        sb.Append(string.Create(inv, $"    iifname \"{parameters.PersonalWireGuardInterface}\" drop\n"));
        sb.Append(string.Create(inv, $"    udp dport {parameters.WireGuardUdpListenPort} accept\n"));
        sb.Append("  }\n\n");

        // 2. FORWARD chain (default DROP; hard GPU-jail -> WAN block)
        sb.Append("  chain forward {\n");
        sb.Append("    type filter hook forward priority 0; policy drop;\n");
        sb.Append("    ct state invalid drop\n");
        sb.Append(string.Create(inv, $"    iifname \"{parameters.GpuHostVethInterface}\" oifname != \"{parameters.PersonalWireGuardInterface}\" drop\n"));
        sb.Append(string.Create(inv, $"    iifname \"{parameters.GpuHostVethInterface}\" oifname \"{parameters.PersonalWireGuardInterface}\" tcp dport 11434 accept\n"));
        sb.Append(string.Create(inv, $"    iifname \"{parameters.PersonalWireGuardInterface}\" oifname \"{parameters.GpuHostVethInterface}\" ct state {{ established, related }} accept\n"));
        sb.Append("  }\n\n");

        // 3. OUTPUT chain (default DROP; per-UID egress lock)
        sb.Append("  chain output {\n");
        sb.Append("    type filter hook output priority 0; policy drop;\n");
        sb.Append("    oif \"lo\" meta skuid { ");
        sb.Append(string.Create(inv, $"{parameters.KernelUid}, {parameters.ShellUid}"));
        sb.Append(" } accept\n");
        sb.Append(string.Create(inv, $"    meta skuid {{ {parameters.SandboxUid}, {parameters.GpuJailUid}, {parameters.ShellUid} }} drop\n"));
        sb.Append(string.Create(inv, $"    oifname \"{parameters.GpuHostVethInterface}\" meta skuid {parameters.KernelUid} ip daddr 10.254.0.2 tcp dport {{ 11434, 11435 }} accept\n"));
        sb.Append(string.Create(inv, $"    meta skuid {parameters.KernelUid} accept\n"));
        sb.Append("  }\n");

        sb.Append("}\n");
        return sb.ToString();
    }

    public static void ApplyAtomicRuleset(FirewallParameters parameters, INftablesLoader loader)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        ArgumentNullException.ThrowIfNull(loader);
        var ruleset = RenderAtomicNftablesRuleset(parameters);
        loader.LoadAtomicRuleset(ruleset);
    }
}
