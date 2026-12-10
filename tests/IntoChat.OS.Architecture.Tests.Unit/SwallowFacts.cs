using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IntoChat.OS.Architecture.Tests.Unit;

// QUAL-04 / House Rule #1: a failure is never swallowed silently. An empty catch is closed at zero.
// A broad catch (bare, or Exception) is unlogged unless it logs at Warning or above, rethrows, or returns a
// failure naming the exception; a typed filter alone is not handling. Any discard of a caught exception
// (_ = ex) and any NullLogger usage in production code are closed at zero. Owed lists the sites that still
// record a best-effort failure only at Debug, and only shrinks.
public sealed class SwallowFacts
{
    internal sealed record Site(int Line, bool Empty, bool BroadUnlogged, bool ExceptionDiscarded, string Snippet);

    internal static IReadOnlyList<Site> Walk(string source)
        => Walk(CSharpSyntaxTree.ParseText(source).GetRoot());

    private static IReadOnlyList<Site> Walk(SyntaxNode root)
    {
        var sites = new List<Site>();
        foreach (var clause in root.DescendantNodes().OfType<CatchClauseSyntax>())
        {
            var empty = clause.Block.Statements.Count == 0 && clause.Filter is null && !IsCancellation(clause);
            var broad = clause.Declaration is null || clause.Declaration.Type.ToString() is "Exception" or "System.Exception";
            var name = clause.Declaration?.Identifier.Text;
            var discardSpans = name is { Length: > 0 }
                ? clause.Block.DescendantNodes()
                    .OfType<AssignmentExpressionSyntax>()
                    .Where(assign => assign.Left is IdentifierNameSyntax { Identifier.Text: "_" }
                        && IsExceptionDiscardExpression(assign.Right, name))
                    .Select(assign => assign.Span)
                    .ToArray()
                : [];
            var exceptionDiscarded = discardSpans.Length > 0;
            var logged = clause.Block.DescendantNodes()
                .Concat(clause.Filter?.DescendantNodes() ?? [])
                .OfType<InvocationExpressionSyntax>()
                .Any(IsHandledLog);
            var rethrows = clause.Block.DescendantNodes().Any(node => node is ThrowStatementSyntax or ThrowExpressionSyntax);
            // A typed filter (when (ex is IOException or ...)) only narrows what is caught; it does not handle the
            // failure by itself. A block that rethrows, or returns a failure value naming the exception, handles it.
            var returnsFailure = name is { Length: > 0 }
                && clause.Block.DescendantNodes().OfType<ReturnStatementSyntax>()
                    .Any(ret => ret.Expression is { } value && Mentions(value, name));
            var handled = logged || rethrows || returnsFailure;
            sites.Add(new Site(
                clause.GetLocation().GetLineSpan().StartLinePosition.Line + 1,
                empty,
                broad && !empty && !handled,
                exceptionDiscarded,
                Snippet(clause)));
        }
        return sites;
    }

    // The first statement of the block, whitespace-collapsed: a stable identity for a site across line moves.
    private static string Snippet(CatchClauseSyntax clause)
        => clause.Block.Statements.Count == 0
            ? "empty"
            : string.Join(' ', clause.Block.Statements[0].ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    internal static IReadOnlyList<int> FindNullLoggerLines(string source)
        => FindNullLoggerLines(CSharpSyntaxTree.ParseText(source).GetRoot());

    private static IReadOnlyList<int> FindNullLoggerLines(SyntaxNode root)
        => root.DescendantTokens()
            .Where(token => token.IsKind(SyntaxKind.IdentifierToken)
                && token.Text is "NullLogger" or "NullLoggerFactory")
            .Select(token => token.GetLocation().GetLineSpan().StartLinePosition.Line + 1)
            .Distinct()
            .ToArray();

    private static bool IsExceptionDiscardExpression(ExpressionSyntax expression, string name) => expression switch
    {
        ParenthesizedExpressionSyntax paren => IsExceptionDiscardExpression(paren.Expression, name),
        CastExpressionSyntax cast => IsExceptionDiscardExpression(cast.Expression, name),
        IdentifierNameSyntax id => id.Identifier.Text == name,
        MemberAccessExpressionSyntax access => IsExceptionDiscardExpression(access.Expression, name),
        ConditionalAccessExpressionSyntax conditional => IsExceptionDiscardExpression(conditional.Expression, name),
        InvocationExpressionSyntax call when call.Expression is MemberAccessExpressionSyntax access => IsExceptionDiscardExpression(access.Expression, name),
        _ => false,
    };

    // Debug and Trace record a breadcrumb, not a failure: only Warning and above (or Swallow.LogSwallowed) handles it.
    private static bool IsHandledLog(InvocationExpressionSyntax call)
    {
        var name = MemberName(call);
        var belowWarning = name.StartsWith("LogDebug", StringComparison.Ordinal)
            || name.StartsWith("LogTrace", StringComparison.Ordinal);
        return (name.StartsWith("Log", StringComparison.Ordinal) && !belowWarning) || IsSystemTraceCall(call);
    }

    private static bool Mentions(SyntaxNode node, string name)
        => node.DescendantTokens().Any(token => token.IsKind(SyntaxKind.IdentifierToken) && token.Text == name);

    // Cancellation is control flow, not a failure: a catch for OperationCanceledException alone may stay empty.
    private static bool IsCancellation(CatchClauseSyntax clause)
        => clause.Declaration?.Type.ToString() is "OperationCanceledException" or "System.OperationCanceledException" or "TaskCanceledException" or "System.Threading.Tasks.TaskCanceledException";

    private static string MemberName(InvocationExpressionSyntax call) => call.Expression switch
    {
        MemberAccessExpressionSyntax access when IsLoggerMessageCall(access) => "Log" + access.Name.Identifier.Text,
        MemberAccessExpressionSyntax access => access.Name.Identifier.Text,
        MemberBindingExpressionSyntax binding => binding.Name.Identifier.Text,
        IdentifierNameSyntax name => name.Identifier.Text,
        _ => "",
    };

    private static bool IsLoggerMessageCall(MemberAccessExpressionSyntax access)
        => access.Expression is IdentifierNameSyntax receiver
            && receiver.Identifier.Text.EndsWith("Log", StringComparison.Ordinal)
            && !receiver.Identifier.Text.Contains("Null", StringComparison.Ordinal);

    private static bool IsSystemTraceCall(InvocationExpressionSyntax call)
        => call.Expression is MemberAccessExpressionSyntax access
            && access.Expression.ToString() is "Trace" or "System.Diagnostics.Trace"
            && access.Name.Identifier.Text is "TraceError" or "TraceWarning";

    private static readonly Lazy<CachedSource[]> ProductionSources = new(() =>
        SyntaxCache.GetAll(Repository.ProjectFiles("*.cs",
            _ => true,
            project => !project.Name.Contains(".Tests", StringComparison.Ordinal) && !project.Name.Contains(".Testing", StringComparison.Ordinal))));

    private static readonly Lazy<List<(string Key, IReadOnlyList<Site> Sites)>> CachedScan = new(() =>
        ProductionSources.Value
            .Where(src => src.Text.Contains("catch", StringComparison.Ordinal))
            .Select(src => (Repository.ProjectKey(src.FullPath), Walk(src.Root)))
            .ToList());

    private static List<(string Key, IReadOnlyList<Site> Sites)> Scan() => CachedScan.Value;

    [Fact]
    public void TheWalkerFindsKnownCatches()
    {
        var sites = Walk(
            "class C { void M() { try { } catch { } try { } catch (System.Exception) { var x = 1; } try { } catch (System.Exception e) { logger.LogDebug(e, \"x\"); } try { } catch (System.Exception) { throw; } try { } catch (System.Exception error) { sink.TrySetException(error); } try { } catch (System.Exception ex) { _ = ex.Message; } try { } catch (System.Exception ex) when (ex is not System.OperationCanceledException) { return; } try { } catch (System.Exception ex) { NullLogger.Instance.LogSwallowed(ex, \"x\"); } } }");
        Assert.Equal(8, sites.Count);
        Assert.True(sites[0].Empty);
        Assert.False(sites[0].BroadUnlogged);
        Assert.False(sites[0].ExceptionDiscarded);
        Assert.True(sites[1].BroadUnlogged);
        Assert.True(sites[2].BroadUnlogged);
        Assert.False(sites[3].BroadUnlogged);
        Assert.True(sites[4].BroadUnlogged);
        Assert.True(sites[5].ExceptionDiscarded);
        Assert.True(sites[5].BroadUnlogged);
        Assert.True(sites[6].BroadUnlogged);
        Assert.False(sites[7].BroadUnlogged);
        var extra = Walk(
            "class D { void M(bool flag) { try { } catch (System.Exception ex) when (ex is System.InvalidOperationException or System.IO.IOException) { } try { } catch (System.Exception ex) when (ex is System.IO.IOException || flag) { } try { } catch (System.Exception ex) { System.Diagnostics.Trace.TraceWarning(ex.Message); } try { } catch (System.Exception ex) when (ex is System.IO.IOException) { return System.Threading.Tasks.Task.FromException(ex); } } }");
        Assert.Equal(4, extra.Count);
        Assert.True(extra[0].BroadUnlogged);
        Assert.True(extra[1].BroadUnlogged);
        Assert.False(extra[2].BroadUnlogged);
        Assert.False(extra[3].BroadUnlogged);
    }

    [Fact]
    public void TheNullLoggerScannerFindsNullLogger()
    {
        Assert.Empty(FindNullLoggerLines("class C { void M(ILogger log) { log.LogDebug(\"ok\"); } }"));
        Assert.Equal([1], FindNullLoggerLines("class C { void M() { NullLogger.Instance.LogSwallowed(new Exception(), \"x\"); } }"));
    }

    [Fact]
    public void NoCatchIsEmpty()
    {
        var offenders = Scan().SelectMany(file => file.Sites.Where(site => site.Empty).Select(site => $"{file.Key}:{site.Line}")).ToArray();
        Assert.True(offenders.Length == 0,
            $"An empty catch hides a failure; log it with Swallow.LogSwallowed ({offenders.Length}): " + string.Join(", ", offenders));
    }

    // Best-effort catches that record the failure only as a Debug/Trace breadcrumb (or lean on a type filter).
    // Each is owed to the theme that makes the failure visible at Warning or hands it to the caller; the list only shrinks.
    private static readonly (string Key, string Snippet)[] Owed =
    [
        new("IntoChat.Aspire/Hosting/AspireBridgeServer.cs", "logger?.LogDebug(error, \"Aspire UDS bridge client session ended.\");"),
        new("IntoChat.Aspire/Hosting/AspireBridgeServer.cs", "logger?.LogDebug(error, \"Could not delete Aspire UDS bridge socket file {SocketPath}.\", path);"),
        new("IntoChat.Aspire/Neurons/Bridge/AspireBridgeClient.cs", "store.SetConnected(false);"),
        new("IntoChat.DevBox.Agent/DevBoxAspireSupervisor.cs", "logger.LogDebug(ex, \"Waiting for AppHost '{SessionKey}' shutdown completed with {Type}.\", sessionKey, ex.GetType().Name);"),
        new("IntoChat.OS.AppHost/Hosting/LocalReset.cs", "await output.WriteLineAsync($\"reset failed: {ex.Message}\", cancellationToken);"),
        new("IntoChat.OS.AppHost/Hosting/Modules/Flutter/FlutterVmService.cs", "(logger ?? global::Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance).LogDebug(error, \"Flutter VM service on 127.0.0.1:{Port} is not ready yet.\", ddsPort);"),
        new("IntoChat.OS.AppHost/Hosting/Modules/Flutter/FlutterVmService.cs", "last = ex;"),
        new("IntoChat.OS.AppHost/Hosting/Modules/Flutter/FlutterWebBuildHealthCheck.cs", "logger.LogDebug(error, \"Flutter web bundle probe failed.\");"),
        new("IntoChat.OS.AppHost/Hosting/Modules/AI/Configuration/AIHostingState.cs", "return false;"),
        new("IntoChat.OS.AppHost/Hosting/Modules/Flutter/Devices/AndroidDeviceProvisioner.cs", "logger.LogDebug(ex, \"Skipped adb reverse tcp:{Port} setup for Android client.\", kernelPort);"),
        new("IntoChat.OS.AppHost/Hosting/Modules/Flutter/Devices/IosDeviceProvisioner.cs", "logger.LogDebug(ex, \"Skipped xcrun devicectl iOS device discovery.\");"),
        new("IntoChat.OS.AppHost/Hosting/Modules/Flutter/Devices/IosDeviceProvisioner.cs", "logger.LogDebug(ex, \"Failed to delete temporary devicectl output '{Path}'.\", tempFile);"),
        new("IntoChat.OS.AppHost/Hosting/Modules/Flutter/Devices/IosDeviceProvisioner.cs", "logger?.LogDebug(ex, \"Could not determine host LAN IPv4 address for iOS client.\");"),
        new("IntoChat.OS.Apps/Creator/CreatorApp.cs", "return null;"),
        new("IntoChat.OS.Apps/Creator/CreatorApp.cs", "return null;"),
        new("IntoChat.OS.Apps/Creator/CreatorApp.cs", "return null;"),
        new("IntoChat.OS.Apps/Settings/SettingsApp.cs", "turn.Log.LogDebug(ex, \"IAppearanceSettings optional; projecting from os.settings.\");"),
        new("IntoChat.OS.Apps/Tasks/TasksApp.cs", "return null;"),
        new("IntoChat.OS.Apps/Tasks/TasksApp.cs", "_logger.LogDebug(error, \"Focus pointer is optional.\");"),
        new("IntoChat.OS.Apps/Tasks/TasksApp.cs", "_logger.LogDebug(error, \"Confirmations inbox is optional in minimal TasksApp hosts.\");"),
        new("IntoChat.OS.Apps/Settings/Sections/AiSettingsDomain.cs", "turn.Log.LogDebug(ex, \"IDevice.Install failed.\");"),
        new("IntoChat.OS.Apps/Settings/Sections/AiSettingsDomain.cs", "turn.Log.LogDebug(ex, \"Skipping ai.stack.preset reset on manual role edit.\");"),
        new("IntoChat.OS.Apps/Settings/Sections/AiSettingsDomain.cs", "turn.Log.LogDebug(ex, \"IModelCatalog.Availability optional during preset selection.\");"),
        new("IntoChat.OS.Apps/Settings/Sections/AiSettingsDomain.cs", "turn.Log.LogDebug(ex, \"Skipping {Key} persistence.\", SettingsControls.AiStackPresetVariable);"),
        new("IntoChat.OS.Apps/Settings/Sections/AiSettingsDomain.cs", "turn.Log.LogDebug(ex, \"Skipping {Key} persistence.\", varKey);"),
        new("IntoChat.OS.Apps/Settings/Sections/AiSettingsDomain.cs", "turn.Log.LogDebug(ex, \"IDevice.Read failed.\");"),
        new("IntoChat.OS.Apps/Settings/Sections/AiSettingsDomain.cs", "turn.Log.LogDebug(ex, \"IModelCatalog.Pick optional.\");"),
        new("IntoChat.OS.Apps/Settings/Sections/AiSettingsDomain.cs", "turn.Log.LogDebug(ex, \"IModelCatalog optional.\");"),
        new("IntoChat.OS.Apps/Settings/Sections/AiSettingsDomain.cs", "turn.Log.LogDebug(ex, \"ComputeNeuron optional.\");"),
        new("IntoChat.OS.Apps/Settings/Sections/AiSettingsDomain.cs", "turn.Log.LogDebug(ex, \"IBrainProviderKeyStatus optional.\");"),
        new("IntoChat.OS.Apps/Settings/Sections/AiSettingsDomain.cs", "turn.Log.LogDebug(ex, \"External ICredentialVault.ListItemsAsync skipped.\");"),
        new("IntoChat.OS.Apps/Settings/Sections/AiSettingsDomain.cs", "turn.Log.LogDebug(ex, \"ISecretVaultPort.Resolve failed.\");"),
        new("IntoChat.OS.Apps/Settings/Sections/AppsSection.cs", "turn.Log.LogDebug(error, \"{App} has no settings of its own.\", app);"),
        new("IntoChat.OS.Apps/Settings/Sections/AppsSection.cs", "turn.Log.LogDebug(ex, \"Installed apps optional.\");"),
        new("IntoChat.OS.Apps/Settings/Sections/ConnectionsSettingsDomain.cs", "turn.Log.LogDebug(error, \"IOAuthDeviceFlow.StartAsync failed.\");"),
        new("IntoChat.OS.Apps/Settings/Sections/ConnectionsSettingsDomain.cs", "turn.Log.LogDebug(error, \"IOAuthDeviceFlow.PollOnceAsync failed for {FlowId}.\", flowId);"),
        new("IntoChat.OS.Apps/Settings/Sections/ConnectionsSettingsDomain.cs", "turn.Log.LogDebug(error, \"IConnection.Probe failed for {ConnectionKey}.\", connectorId);"),
        new("IntoChat.OS.Apps/Settings/Sections/ConnectionsSettingsDomain.cs", "turn.Log.LogDebug(error, \"IConnection.Disconnect failed for {ConnectionKey}.\", connectorId);"),
        new("IntoChat.OS.Apps/Settings/Sections/ConnectionsSettingsDomain.cs", "turn.Log.LogDebug(error, \"IMcpToolConnection.DisconnectServer failed.\");"),
        new("IntoChat.OS.Apps/Settings/Sections/ConnectionsSettingsDomain.cs", "turn.Log.LogDebug(error, \"IConnectionCatalog.Project optional.\");"),
        new("IntoChat.OS.Apps/Settings/Sections/DangerSection.cs", "turn.Log.LogDebug(ex, \"The security posture is unavailable during detached preview.\");"),
        new("IntoChat.OS.Apps/Settings/Sections/DevicesSection.cs", "turn.Log.LogDebug(ex, \"Skipping IDeviceLink.Status.\");"),
        new("IntoChat.OS.Apps/Settings/Sections/DevicesSection.cs", "turn.Log.LogDebug(ex, \"Skipping IDeviceEnrollment.List.\");"),
        new("IntoChat.OS.Apps/Settings/Sections/DevicesSection.cs", "turn.Log.LogDebug(ex, \"Skipping desktop network settings persistence.\");"),
        new("IntoChat.OS.Apps/Settings/Sections/DevicesSection.cs", "turn.Log.LogDebug(ex, \"Skipping IDeviceLink call in minimal host.\");"),
        new("IntoChat.OS.Apps/Settings/Sections/WorkspaceSettingsDomain.cs", "turn.Log.LogDebug(ex, \"Handle lookup unavailable.\");"),
        new("IntoChat.OS.Apps/Settings/Sections/WorkspaceSettingsDomain.cs", "turn.Log.LogDebug(ex, \"FriendsNeuron optional.\");"),
        new("IntoChat.OS.Apps/Settings/Sections/WorkspaceSettingsDomain.cs", "turn.Log.LogDebug(ex, \"ApprovalsNeuron optional.\");"),
        new("IntoChat.OS.Apps/Settings/Sections/WorkspaceSettingsDomain.cs", "turn.Log.LogDebug(ex, \"IOffers optional.\");"),
        new("IntoChat.OS.Apps/Settings/Sections/WorkspaceSettingsDomain.cs", "turn.Log.LogDebug(ex, \"IOffers.RevokeAll optional.\");"),
        new("IntoChat.OS.Apps/SoftwareEngineering/Screens/ArchitectWorkbenchScreen.cs", "_logger?.LogDebug(ex, \"Optional child control skipped in unattached or background screen context.\");"),
        new("IntoChat.OS.Client/ClientProof.cs", "return null;"),
        new("IntoChat.OS.Contracts/KernelBootManifest.cs", "return new DesktopNetworkSettings();"),
        new("IntoChat.OS.Desktop/IntoChat.OS.Desktop.cs", "await File.AppendAllTextAsync( Path.Combine(layout.LogsDirectory, \"launcher.log\"), $\"{DateTimeOffset.Now:O} {failure}{Environment.NewLine}\");"),
        new("IntoChat.OS.Desktop/IntoChat.OS.Desktop.cs", "Console.Error.WriteLine($\"Update check failed: {ex.Message}\");"),
        new("IntoChat.OS.Desktop/IntoChat.OS.Desktop.cs", "Console.Error.WriteLine(failure.Message);"),
        new("IntoChat.OS.Kernel/OsWorkspaceRoot.cs", "logger.LogDebug(error, \"Initial workspace window seed skipped in {Brain}.\", scope);"),
        new("IntoChat.OS.Kernel/DevUI/RunsPage.cs", "global::Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance.LogDebug(ex, \"IBehaviorHost unavailable on /runs.json.\");"),
        new("IntoChat.OS.Kernel/Platform/BrainRelayTransportHosting.cs", "return false;"),
        new("IntoChat.OS.Kernel/Platform/NeuronsGrpcService.cs", "logger.LogDebug(error, \"A watch pump ended with an error after the stream closed\");"),
        new("IntoChat.OS.Kernel/Platform/NeuronsGrpcService.cs", "logger.LogDebug(error, \"A plain watch of {Source} ended with an error\", key);"),
        new("IntoChat.OS.Kernel/Sandbox/LocalConfinedSandboxHost.cs", "_logger.LogDebug(error, \"Local sandbox worker output reader stopped.\");"),
        new("IntoChat.OS.Kernel/Sandbox/LocalConfinedSandboxHost.cs", "_logger.LogDebug(killError, \"Kill during local sandbox worker shutdown.\");"),
        new("IntoChat.OS.Kernel/Sandbox/LocalConfinedSandboxHost.cs", "_logger.LogDebug(error, \"Waiting on local sandbox worker stream readers during dispose.\");"),
        new("IntoChat.OS.Kernel/Composition/Capabilities/KernelCapabilityConnections.cs", "_logger.LogDebug(error, \"LocalDisk module is optional in isolated test hosts for {Brain}\", brain.Value);"),
        new("IntoChat.OS.Kernel/Composition/Capabilities/KernelCapabilityConnections.cs", "_logger.LogDebug(error, \"The workspace (cloud module) is not hosted for {Brain}\", brain.Value);"),
        new("IntoChat.OS.Kernel/Composition/Operations/LocalOperationDriverLifetime.cs", "_logger.LogDebug(\"Local operation lifetime capture is unavailable ({ExceptionType}).\", error.GetType().Name);"),
        new("IntoChat.OS.Kernel/Composition/Operations/LocalOperationDriverLifetime.cs", "_logger.LogDebug(\"Local operation lifetime observation is unavailable ({ExceptionType}).\", error.GetType().Name);"),
        new("IntoChat.OS.Kernel/Composition/Operations/SystemLocalProcessProbe.cs", "_logger.LogDebug(\"Local process namespace observation is unavailable ({ExceptionType}).\", error.GetType().Name);"),
        new("IntoChat.OS.Kernel/Composition/Operations/SystemLocalProcessProbe.cs", "_logger.LogDebug(\"Local process incarnation observation is unavailable ({ExceptionType}).\", error.GetType().Name);"),
        new("IntoChat.OS.ServiceDefaults/ServiceDefaults/TelemetryExportBarrier.cs", "app.Logger.LogDebug(error, \"Telemetry export barrier flush failed.\");"),
        new("IntoChat.OS.UI/AggregateScreen.cs", "logger.LogDebug(error, \"{Contract} ({Key}) is optional in standalone hosts.\", typeof(T).Name, key);"),
        new("IntoChat.OS.UI/AggregateScreen.cs", "logger.LogDebug(error, \"Following {Neuron} ({Key}) is optional in standalone hosts.\", typeof(TNeuron).Name, key);"),
        new("IntoChat.OS.Modules.AI.Generators/ModelsGenerator.cs", "Report(context, $\"Malformed models.json ('{path}'): {ex.Message}\");"),
        new("IntoChat.OS.Modules.AI/Agents/AgentTurnEngineNeuron.cs", "Logger.LogDebug(ex, \"ai.turn-engine posture check skipped.\");"),
        new("IntoChat.OS.Modules.AI/Agents/AgentTurnEngineNeuron.cs", "Logger.LogDebug(ex, \"Could not read conversation view for {ConversationKey}; continuing with empty transcript.\", conversationKey);"),
        new("IntoChat.OS.Modules.AI/Agents/AgentTurnEngineNeuron.cs", "Logger.LogDebug(ex, \"Could not read seated agent '{Handle}' for {ConversationKey}.\", handle, conversationKey);"),
        new("IntoChat.OS.Modules.AI/Agents/AgentTurnEngineNeuron.cs", "ownerStampFailure = ex;"),
        new("IntoChat.OS.Modules.AI/Agents/AgentTurnEngineNeuron.cs", "Logger.LogDebug(ex, \"AgentTurnEngineNeuron turn cancelled during teardown for {ConversationKey}.\", conversationKey);"),
        new("IntoChat.OS.Modules.AI/Agents/AgentTurnEngineNeuron.cs", "Logger.LogDebug(ex, \"Writing conversation summary context failed.\");"),
        new("IntoChat.OS.Modules.AI/Agents/AgentTurnEngineNeuron.cs", "Logger.LogDebug(ex, \"Memory recall skipped during turn setup.\");"),
        new("IntoChat.OS.Modules.AI/Agents/AgentTurnEngineNeuron.cs", "Logger.LogDebug(ex, \"Unified Qdrant/RelateDB pre-turn recall skipped during turn setup.\");"),
        new("IntoChat.OS.Modules.AI/Agents/AgentTurnEngineNeuron.cs", "Logger.LogDebug(ex, \"WorkingMemory User slice read skipped during turn setup.\");"),
        new("IntoChat.OS.Modules.AI/Agents/AgentTurnEngineNeuron.cs", "Logger.LogDebug(ex, \"Writing memory recall context failed.\");"),
        new("IntoChat.OS.Modules.AI/Conversations/ConversationNeuron.cs", "Logger.LogDebug(error, \"CancelTurnAsync failed for {RunId}.\", cancelledRunId);"),
        new("IntoChat.OS.Modules.AI/Conversations/ConversationNeuron.cs", "Logger.LogDebug(ex, \"Voiced episode memory indexing skipped for {ConversationId}.\", ConvId.Value);"),
        new("IntoChat.OS.Modules.AI/Conversations/ConversationNeuron.cs", "Logger.LogDebug(ex, \"Turn chunk memory indexing skipped for brain {BrainId}.\", targetBrain.Value);"),
        new("IntoChat.OS.Modules.AI/Conversations/SessionListProjectionNeuron.cs", "Logger.LogDebug(error, \"Thread directory could not be touched for conversation {ConversationId}.\", changed.Id);"),
        new("IntoChat.OS.Modules.AI/Memory/MemoryConsolidationNeuron.cs", "Logger.LogDebug(error, \"Unified Qdrant/RelateDB consolidation skipped for turn {RunId}.\", settled.RunId);"),
        new("IntoChat.OS.Modules.AI/Memory/VectorMemoryIndex.cs", "_logger?.LogDebug(ex, \"Background semantic vector backfill skipped for brain '{BrainId}'.\", brainId);"),
        new("IntoChat.OS.Modules.AI/Models/ModelCatalog.cs", "_services.GetService<ILoggerFactory>()?.CreateLogger<ModelCatalog>() ?.LogDebug(error, \"User settings for brain '{BrainId}' are unavailable; skipping person role override.\", brainId);"),
        new("IntoChat.OS.Modules.AI/Models/ModelCatalogNeuron.cs", "logger?.LogDebug(error, \"User settings for brain '{BrainId}' are unavailable; skipping person role override.\", Id.Brain.Value);"),
        new("IntoChat.OS.Modules.AI/SystemOne/LocalSystemOneEscalator.cs", "return null;"),
        new("IntoChat.OS.Modules.AI/Calls/Application/CallPorts.cs", "logger?.LogDebug(ex, \"Call archive sync on join failed for brain {BrainId}.\", me.Value);"),
        new("IntoChat.OS.Modules.AI/Calls/Infrastructure/InoLiveKitSessionHost.cs", "logger.LogDebug(ex, \"Could not set LiveKit display name for room {RoomId}.\", roomId.Value);"),
        new("IntoChat.OS.Modules.AI/Calls/Infrastructure/InoLiveKitSessionHost.cs", "logger.LogDebug(ex, \"Caption audio stream ended for participant {Participant}.\", pId);"),
        new("IntoChat.OS.Modules.AI/Calls/Infrastructure/InoLiveKitSessionHost.cs", "logger.LogDebug(ex, \"Track pump drain finished with notice for room {RoomId}.\", roomId.Value);"),
        new("IntoChat.OS.Modules.AI/Calls/Infrastructure/InoLiveKitSessionHost.cs", "logger.LogDebug(ex, \"Error disposing realtime session for room {RoomId}.\", roomId.Value);"),
        new("IntoChat.OS.Modules.AI/Calls/Infrastructure/InoLiveKitSessionHost.cs", "logger.LogDebug(ex, \"Could not resolve directory owner for LiveKit host brain {BrainId}; falling back to AI module caller.\", hostBrain.Value);"),
        new("IntoChat.OS.Modules.AI/Calls/Infrastructure/InoLiveKitSessionHost.cs", "logger.LogDebug(ex, \"Could not read recent conversation history for LiveKit call instructions.\");"),
        new("IntoChat.OS.Modules.AI/Calls/Infrastructure/InoLiveKitSessionHost.cs", "logger.LogDebug(ex, \"Could not load personal memory context for LiveKit solo call instructions.\");"),
        new("IntoChat.OS.Modules.AI/Calls/Infrastructure/InoLiveKitSessionHost.cs", "logger.LogDebug(ex, \"Failed to post LiveKit call summary for room {RoomId}.\", roomId.Value);"),
        new("IntoChat.OS.Modules.AI/Calls/Infrastructure/InoLiveKitSessionHost.cs", "logger.LogDebug(ex, \"Timed out or noticed error stopping LiveKit session for room {RoomId}.\", session.RoomId);"),
        new("IntoChat.OS.Modules.AI/Calls/Infrastructure/InoLiveKitSessionHost.cs", "logger.LogDebug(ex, \"Error disconnecting LiveKit room.\");"),
        new("IntoChat.OS.Modules.AI/Calls/Infrastructure/InoLiveKitSessionHost.cs", "logger.LogDebug(ex, \"Error disposing LiveKit room.\");"),
        new("IntoChat.OS.Modules.AI/Calls/Infrastructure/InoLiveKitSessionHost.cs", "logger.LogDebug(ex, \"Failed to publish LiveKit call event DataPacket.\");"),
        new("IntoChat.OS.Modules.AI/Calls/Infrastructure/ParticipantSpeechTranscriber.cs", "logger.LogDebug(ex, \"Interim transcription drain failed for participant {Participant}.\", participantIdentity);"),
        new("IntoChat.OS.Modules.AI/Calls/Infrastructure/ParticipantSpeechTranscriber.cs", "logger.LogDebug(ex, \"Publishing the transcription-unavailable notice failed.\");"),
        new("IntoChat.OS.Modules.AI/Calls/Infrastructure/RealtimeVoiceTurnEngine.cs", "logger.LogDebug(ex, \"Could not persist voice exchange for room {RoomId}.\", roomId.Value);"),
        new("IntoChat.OS.Modules.AI/Calls/Infrastructure/RealtimeVoiceTurnEngine.cs", "logger.LogDebug(ex, \"Realtime interrupt/cancel signal failed.\");"),
        new("IntoChat.OS.Modules.AI/Calls/Infrastructure/RealtimeVoiceTurnEngine.cs", "logger.LogDebug(ex, \"Realtime response trigger failed.\");"),
        new("IntoChat.OS.Modules.AI/Calls/Presentation/CallsEndpoints.cs", "services.GetService<ILoggerFactory>() ?.CreateLogger(nameof(CallsEndpoints)) .LogDebug(ex, \"Optional shared call activity fanout skipped for room '{RoomId}'.\", roomId);"),
        new("IntoChat.OS.Modules.AI/Calls/Presentation/CallsEndpoints.cs", "logger?.LogDebug(ex, \"Could not read voice preferences for brain {BrainId}.\", brainId.Value);"),
        new("IntoChat.OS.Modules.AI/Devices/Link/DeviceCapabilityReporter.cs", "_logger.LogDebug(error, \"Could not enumerate consented folder labels for capability heartbeat.\");"),
        new("IntoChat.OS.Modules.AI/Devices/Link/DeviceCredentials.cs", "return null;"),
        new("IntoChat.OS.Modules.AI/Devices/Link/DeviceWorker.cs", "_logger.LogDebug(error, \"Could not persist revoked device link status immediately; status will reconcile on next check.\");"),
        new("IntoChat.OS.Modules.AI/Calls/Infrastructure/Media/LiveKitAudioBridge.cs", "_logger.LogDebug(ex, \"LiveKit audio stream pump ended.\");"),
        new("IntoChat.OS.Modules.AI/Calls/Infrastructure/Media/LiveKitAudioBridge.cs", "_logger.LogDebug(ex, \"LiveKit video stream pump ended.\");"),
        new("IntoChat.OS.Modules.AI/Devices/Runtimes/LlamaCpp/LlamaCppRuntime.cs", "_logger.LogDebug(error, \"Could not delete llama.cpp directory {Path}.\", path);"),
        new("IntoChat.OS.Modules.AI/Devices/Runtimes/SherpaOnnx/SherpaOnnxRuntime.cs", "_logger.LogDebug(error, \"Could not delete sherpa-onnx directory {Path}.\", path);"),
        new("IntoChat.OS.Modules.AI/Devices/Runtimes/SherpaOnnx/SherpaOnnxRuntime.cs", "_logger.LogDebug(error, \"Could not delete sherpa-onnx file {Path}.\", path);"),
        new("IntoChat.OS.Modules.Identity.Contracts/Accounts/PresenceFile.cs", "return null;"),
        new("IntoChat.OS.Modules.Identity/Accounts/IdentityEndpoints.cs", "http.RequestServices?.GetService<ILoggerFactory>() ?.CreateLogger(typeof(IdentityEndpoints)) .LogDebug(ex, \"Membership lookup skipped for session read on brain '{BrainId}'.\", caller.Brain.Value);"),
        new("IntoChat.OS.Modules.Identity/Connections/ConnectionBindings.cs", "return false;"),
        new("IntoChat.OS.Modules.Identity/Connections/ConnectionService.cs", "logger?.LogDebug(error, \"Probing {ConnectionKey} failed.\", key);"),
        new("IntoChat.OS.Modules.Identity/Secrets/GuestSecretVault.cs", "return Task.FromResult(SecretVaultResult.Denied);"),
        new("IntoChat.OS.Modules.Infrastructure/ClickHouse/ClickHouseHealthCheck.cs", "return HealthCheckResult.Degraded(\"ClickHouse is unreachable.\");"),
        new("IntoChat.OS.Modules.Infrastructure/RelateDb/RelateGraphService.cs", "_database = null;"),
        new("IntoChat.OS.Modules.Infrastructure/Storage/LocalCloudNeuron.cs", "return true;"),
        new("IntoChat.OS.Modules.Infrastructure/Storage/LocalVolumes.cs", "return Quota.Unknown;"),
        new("IntoChat.OS.Modules.Infrastructure/Storage/LocalVolumes.cs", "return Quota.Unknown;"),
        new("IntoChat.OS.Modules.Infrastructure/Windows/WindowsFolderWatcher.cs", "_logger?.LogDebug(error, \"Ignoring transient directory enumeration on '{FullPath}'.\", fullPath);"),
        new("IntoChat.OS.Modules.Infrastructure/Windows/WindowsFolderWatcher.cs", "_logger?.LogDebug(error, \"Ignoring confined or transient path event '{FullPath}' on '{Root}'.\", fullPath, entry.NormalizedRoot);"),
        new("IntoChat.OS.Modules.Plugins/Mcp/McpServersBootstrap.cs", "_logger?.LogDebug(error, \"MCP seed provider {Provider} failed.\", provider.GetType().Name);"),
        new("IntoChat.OS.Modules.Plugins/Webhooks/CloudflaredPidFile.cs", "return false;"),
        new("IntoChat.OS.Modules.Plugins/Webhooks/CloudflaredPidFile.cs", "return null;"),
        new("IntoChat.OS.Modules.Plugins/Webhooks/TunnelSwitch.cs", "return null;"),
        new("IntoChat.OS.Modules.Plugins/Webhooks/WebhookEndpoint.cs", "logger.LogDebug(error, \"A webhook delivery to {Connector} failed.\", segments[2]);"),
        new("IntoChat.OS.Modules.Plugins/GitHub/Webhook/GitHubHookReceiver.cs", "return null;"),
        new("IntoChat.OS.Modules.Plugins/Linear/Screens/LinearApp.cs", "GetLogger().LogDebug(error, \"Reading the Linear connection for its app failed.\");"),
        new("IntoChat.OS.Modules.Plugins/Linear/Twins/LinearTeamNeuron.cs", "GetLogger().LogDebug(error, \"Reading Linear connection metadata while creating issue in team {TeamKey} failed.\", teamKey);"),
        new("IntoChat.OS.Modules.Plugins/Linear/Twins/LinearTwinSupport.cs", "logger.LogDebug(error, \"No Linear connection catalog entry is available; running in local twin mode.\");"),
        new("IntoChat.OS.Modules.Plugins/Linear/Twins/LinearTwinSupport.cs", "logger.LogDebug(error, \"Reading remote Linear {Kind} {Key} fell back to local state.\", op.Kind, op.Key);"),
        new("IntoChat.OS.Modules.Plugins/Linear/Workspace/LinearWorkspaceNeuron.cs", "await SaveQuietly(Snapshot with { Secrets = new Dictionary<string, SealedSecret>(StringComparer.Ordinal) }).ConfigureAwait(true);"),
        new("IntoChat.OS.Modules.Plugins/Muncly/Screens/EmbedPolicy.cs", "log.LogDebug(\"Checking whether {Url} allows framing: a redirect leads where the kernel may not follow; opening it externally.\", url);"),
        new("IntoChat.OS.Modules.Plugins/Muncly/Screens/EmbedPolicy.cs", "log.LogDebug(\"Checking whether {Url} allows framing: its host resolves to an address the kernel may not call; opening it externally.\", url);"),
        new("IntoChat.OS.Modules.Plugins/Google/Gmail/Provider/GmailApi.cs", "_logger.LogDebug(\"Google read transport failed with {FailureType}.\", error.GetType().Name);"),
        new("IntoChat.OS.Modules.Plugins/Google/Gmail/Provider/GmailApi.cs", "_logger.LogDebug(\"Google error response body was invalid ({FailureType}); using HTTP status.\", error.GetType().Name);"),
        new("IntoChat.OS.Modules.Roslyn/Workspace/DevBoxRoslynWorkspaceLoader.cs", "logger?.LogDebug(ex, \"Could not parse slnx '{SlnxPath}'; falling back to csproj discovery.\", slnxPath);"),
        new("IntoChat.OS.Modules.Roslyn/Workspace/DevBoxRoslynWorkspaceLoader.cs", "logger?.LogDebug(ex, \"Could not parse sln '{SlnPath}'; falling back to csproj discovery.\", slnPath);"),
        new("IntoChat.OS.Modules.Roslyn/Workspace/DevBoxRoslynWorkspaceLoader.cs", "logger?.LogDebug(ex, \"Could not inspect csproj XML for '{CsprojPath}'; using SDK defaults.\", csprojPath);"),
        new("IntoChat.OS.Modules.Roslyn/Workspace/DevBoxRoslynWorkspaceLoader.cs", "logger?.LogDebug(ex, \"Could not read project.assets.json at '{AssetsPath}'.\", assetsPath);"),
        new("IntoChat.OS.Modules.Roslyn/Workspace/DevBoxRoslynWorkspaceLoader.cs", "return false;"),
        new("IntoChat.OS.Modules.Workspace/Apps/AppNeuron.cs", "(logger ?? services?.GetService<ILogger<AppNeuron>>())?.LogDebug( error, \"Connection catalog unavailable while validating slot bindings for app {App}.\", Key);"),
        new("IntoChat.OS.Modules.Workspace/Chat/ChatWorkspaceCommandService.cs", "host.Logger.LogDebug(error, \"Optional conversation rename sync skipped for '{ThreadId}'.\", cleanId);"),
        new("IntoChat.OS.Modules.Workspace/Chat/ChatWorkspaceCommandService.cs", "host.Logger.LogDebug(error, \"Best-effort conversation Leave skipped for '{ThreadId}'.\", cleanId);"),
        new("IntoChat.OS.Modules.Workspace/Chat/ChatWorkspaceCommandService.cs", "host.Logger.LogDebug(error, \"Optional conversation SetTyping skipped for '{ThreadId}'.\", cleanId);"),
        new("IntoChat.OS.Modules.Workspace/Chat/ChatWorkspaceCommandService.cs", "host.Logger.LogDebug(error, \"Optional conversation Here heartbeat skipped for '{ThreadId}'.\", cleanId);"),
        new("IntoChat.OS.Modules.Workspace/Chat/ChatWorkspaceCommandService.cs", "host.Logger.LogDebug(error, \"Optional seated agent check skipped.\");"),
        new("IntoChat.OS.Modules.Workspace/Chat/ChatWorkspaceCommandService.cs", "host.Logger.LogDebug(error, \"Optional IUserSettings.Read skipped during chat command.\");"),
        new("IntoChat.OS.Modules.Workspace/Chat/ChatWorkspaceNeuron.cs", "GetLogger().LogDebug(error, \"Default Ino C# behavior mounting skipped during ChatWorkspaceNeuron activation.\");"),
        new("IntoChat.OS.Modules.Workspace/Chat/ChatWorkspaceQueryService.cs", "logger.LogDebug(error, \"Optional chat query read skipped ({Context}).\", context);"),
        new("IntoChat.OS.Modules.Workspace/DevBox/DevBoxWorkspaceCore.cs", "logger.LogDebug(ex, \"Skipped .git/info/exclude update for {RepoRoot}.\", repoRoot);"),
        new("IntoChat.OS.Modules.Workspace/Friends/FriendsCommandService.cs", "host.Logger.LogDebug(error, \"Best-effort cloud friend-code consume after acceptance failed for brain '{Brain}'.\", host.OwnBrain.Value);"),
        new("IntoChat.OS.Modules.Workspace/Friends/FriendsCommandService.cs", "host.Logger.LogDebug(error, \"Best-effort decline notification failed for request '{RequestId}'.\", existing.RequestId);"),
        new("IntoChat.OS.Modules.Workspace/Friends/FriendsQueryService.cs", "logger.LogDebug(error, \"Optional profile read skipped while building friends directory for brain '{Brain}'.\", ownBrain.Value);"),
        new("IntoChat.OS.Modules.Workspace/Friends/FriendsQueryService.cs", "logger.LogDebug(error, \"Optional direct-thread batch lookup skipped while building friends directory for brain '{Brain}'.\", ownBrain.Value);"),
        new("IntoChat.OS.Modules.Workspace/Friends/FriendsQueryService.cs", "logger.LogDebug(error, \"Public profile search skipped for '{Prefix}'.\", normalized);"),
        new("IntoChat.OS.Modules.Workspace/Friends/FriendsQueryService.cs", "logger.LogDebug(error, \"Optional own-profile read skipped during handle lookup for '@{Handle}'.\", normalized);"),
        new("IntoChat.OS.Modules.Workspace/Marketplace/MarketplaceHandleLandingRenderer.cs", "logger?.LogDebug(error, \"Public handle profile lookup failed for {Handle}.\", normalizedHandle);"),
        new("IntoChat.OS.Modules.Workspace/System/UserSettingsNeuron.cs", "global::Microsoft.Extensions.Logging.LoggerExtensions.LogDebug( GetLogger(), error, \"Skipping optional os.profile DisplayName sync for '{DisplayName}'.\", next.DisplayName);"),
        new("IntoChat.OS.Modules.Workspace/Files/Sharing/SharedWithMeNeuron.cs", "pointers.AddRange(State.Pointers.Where(pointer => pointer.OwnerBrain == friend.Brain.Value));"),
        new("IntoChat.OS.Apps/Experiences/Ino/ino-router.cs", "System.Diagnostics.Trace.TraceInformation($\"ino-router SystemOne fallback to direct turn: {ex.Message}\");"),
        new("IntoChat.OS.Modules.AI/Memory/EpisodeMemoryPipeline.cs", "System.Diagnostics.Trace.TraceInformation($\"EpisodeMemoryPipeline RelateDB context query skipped: {ex.Message}\");"),
        new("IntoChat.OS.Modules.AI/Memory/EpisodeMemoryPipeline.cs", "System.Diagnostics.Trace.TraceInformation($\"EpisodeMemoryPipeline turn graph upsert skipped: {ex.Message}\");"),
        new("IntoChat.OS.Modules.AI/Memory/EpisodeMemoryPipeline.cs", "System.Diagnostics.Trace.TraceInformation($\"EpisodeMemoryPipeline episode graph upsert skipped: {ex.Message}\");"),
        new("IntoChat.OS.Modules.AI/Memory/MemoryNeuron.cs", "System.Diagnostics.Trace.TraceInformation($\"ai.memory RelateDB fact mirror skipped: {ex.Message}\");"),
        new("IntoChat.OS.Modules.AI/Memory/MemoryNeuron.cs", "System.Diagnostics.Trace.TraceInformation($\"ai.memory RelateDB edge mirror skipped: {ex.Message}\");"),
        new("IntoChat.OS.Modules.AI/Memory/MemoryWriterNeuron.cs", "System.Diagnostics.Trace.TraceInformation($\"ai.memory-writer graph link skipped: {ex.Message}\");"),
        new("IntoChat.OS.Modules.AI/Memory/PersonalMemoryNeuron.cs", "System.Diagnostics.Trace.TraceInformation($\"ai.personal-memory WorkingMemory preference sync skipped: {ex.Message}\");"),
        new("IntoChat.OS.Modules.AI/Memory/PersonalMemoryNeuron.cs", "System.Diagnostics.Trace.TraceInformation($\"ai.personal-memory RelateDB lookup skipped: {ex.Message}\");"),
        new("IntoChat.OS.Modules.AI/Memory/PersonalMemoryNeuron.cs", "System.Diagnostics.Trace.TraceInformation($\"ai.personal-memory RelateDB PersonBrief skipped: {ex.Message}\");"),
        new("IntoChat.OS.Modules.AI/Memory/PersonalMemoryNeuron.cs", "System.Diagnostics.Trace.TraceInformation($\"ai.personal-memory RelateDB ReadRecording skipped: {ex.Message}\");"),
        new("IntoChat.OS.Modules.Infrastructure/Qdrant/QdrantStore.cs", "System.Diagnostics.Trace.TraceInformation($\"Qdrant index ensure skipped for '{fieldName}': {ex.Message}\");"),
        new("IntoChat.OS.Modules.Workspace/Behaviors/BehaviorAuthoringNeuron.cs", "System.Diagnostics.Trace.TraceInformation($\"behavior.authoring consent card skipped: {ex.Message}\");"),
        new("IntoChat.OS.Modules.Workspace/Behaviors/BehaviorAuthoringNeuron.cs", "System.Diagnostics.Trace.TraceInformation($\"behavior.authoring share card skipped: {ex.Message}\");"),
        new("IntoChat.OS.Modules.Workspace/System/UserSettingsNeuron.cs", "System.Diagnostics.Trace.TraceInformation($\"os.settings skipped clearing stale inference model: {ex.Message}\");"),
        new("IntoChat.OS.Modules.Workspace/Shell/Workspace/WorkspaceNeuron.cs", "System.Diagnostics.Trace.TraceInformation($\"CreativeStudio switch-studio skipped for '{studio.Id}': {ex.Message}\");"),
    ];

    [Fact]
    public void NoBroadCatchIsUnlogged()
    {
        var offenders = Scan()
            .SelectMany(file => file.Sites.Where(site => site.BroadUnlogged).Select(site => (file.Key, site.Snippet)))
            .ToArray();
        var unexpected = offenders
            .Where(site => !Owed.Contains(site))
            .Select(site => $"{site.Key}: {site.Snippet}")
            .ToArray();
        Assert.True(unexpected.Length == 0,
            "A broad catch must log at Warning or above, rethrow, or return the failure to its caller:"
            + Environment.NewLine + string.Join(Environment.NewLine, unexpected));

        var stale = Owed
            .Where(owed => !offenders.Contains(owed))
            .Select(owed => $"{owed.Key}: {owed.Snippet}")
            .ToArray();
        Assert.True(stale.Length == 0,
            "The catch now handles the failure; remove it from Owed so the list only shrinks:"
            + Environment.NewLine + string.Join(Environment.NewLine, stale));
    }

    [Fact]
    public void NoExceptionIsDiscardedInCatch()
    {
        var offenders = Scan().SelectMany(file => file.Sites.Where(site => site.ExceptionDiscarded).Select(site => $"{file.Key}:{site.Line}")).ToArray();
        Assert.True(offenders.Length == 0,
            "A catch must never discard the caught exception with `_ = ex`; log it instead: " + string.Join(", ", offenders));
    }
}
