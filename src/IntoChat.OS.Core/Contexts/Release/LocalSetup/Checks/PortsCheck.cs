using System.Globalization;
using System.Text.RegularExpressions;

namespace IntoChat.OS.LocalSetup.Checks;

// The ports the AppHost's launch profile binds on 127.0.0.1 (dashboard, resource service, gateway), plus the configured
// UI port, plus the shell's three when it is on.
public sealed partial class PortsCheck : IPreflightCheck
{
    public const string Id = "ports";
    // ASPIRE_DASHBOARD_OTLP_ENDPOINT_URL, ASPIRE_DASHBOARD_OTLP_HTTP_ENDPOINT_URL, ASPIRE_DASHBOARD_MCP_ENDPOINT_URL and
    // ASPIRE_RESOURCE_SERVICE_ENDPOINT_URL, plus the applicationUrl, in src/IntoChat.OS.AppHost/Properties/launchSettings.json.
    public static readonly IReadOnlyList<int> FixedPorts = [15100, 17197, 21123, 21124, 21125, 22146];
    // Mirrored from the AppHost's ShellNames (FlutterDdsPort, FlutterVmServicePort, FlutterWebPort); the shell hosting
    // owns those constants and this preflight runs before the AppHost module hosting is loaded.
    private const int FlutterDdsPort = 54721;
    private const int FlutterVmServicePort = 54722;
    private const int FlutterWebPort = 54723;
    private static readonly IReadOnlyList<int> ShellPorts = [FlutterDdsPort, FlutterVmServicePort, FlutterWebPort];

    [GeneratedRegex(@"^\s*(\d+)\s+(\d+)\s*\*?\s*$", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex Range();

    public async Task<IReadOnlyList<CheckResult>> RunAsync(PreflightContext context, CancellationToken cancellationToken)
    {
        var excluded = new List<(int Start, int End)>();
        if (context.Environment.IsWindows)
        {
            var netsh = await context.Environment.RunAsync("netsh", ["int", "ipv4", "show", "excludedportrange", "protocol=tcp"], cancellationToken).ConfigureAwait(false);
            if (netsh.ExitCode == 0)
            {
                foreach (Match match in Range().Matches(netsh.StdoutText))
                {
                    excluded.Add((int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture)));
                }
            }
        }

        IReadOnlyList<int> ports = context.Options.ShellEnabled
            ? [context.UiPort, .. FixedPorts, .. ShellPorts]
            : [context.UiPort, .. FixedPorts];
        var results = new List<CheckResult>();
        foreach (var port in ports)
        {
            if (excluded.Any(range => port >= range.Start && port <= range.End))
            {
                results.Add(CheckResult.Fail($"port-{port}", $"port {port} is excluded by Windows.", $"Release the reserved range (netsh int ipv4 show excludedportrange protocol=tcp) or reboot; port {port} is fixed."));
            }
            else if (!context.Environment.CanBind(port))
            {
                results.Add(CheckResult.Fail($"port-{port}", $"port {port} is in use.", $"Stop the process using port {port} (netstat -ano | findstr :{port})."));
            }
        }
        return results.Count == 0 ? [CheckResult.Pass(Id, $"{ports.Count} fixed ports are free.")] : results;
    }
}
