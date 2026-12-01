using System.Diagnostics;
using System.Text.Json;
using DigitalBrain;
using IntoChat.OS.Modules.Mcp;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps.Flows;

public sealed record NeuronExpectation(
    string Contract,
    string Key,
    string Method,
    string Arguments,
    string Expected);

// Written by the change's author: what to ask the candidate and what it must answer. The budget is
// the plan's, never a global timeout. A durable candidate (aspire.candidate) and an engineering run's
// live-verify both carry one; their stored and wire shape is frozen (AspireStoredStateFacts).
public sealed record VerificationPlan(
    NeuronExpectation[] Calls,
    string[] Spans,
    TimeSpan Budget);

public sealed record VerificationCheck(string Name, bool Passed, string Detail);

public sealed record VerificationReport(VerificationCheck[] Checks, TimeSpan Elapsed)
{
    public bool Passed => Checks.All(check => check.Passed);
    public string? FirstFailure => Checks.FirstOrDefault(check => !check.Passed)?.Name;
}

// The one check runner for a VerificationPlan: it connects the brain's MCP connection neuron to a running OS's
// /brains/{brain}/mcp endpoint, asks it for its brain, optionally reconciles and lists its apps, runs the plan's
// calls through neurons_call and counts the plan's spans. It stops at the first failing check.
public static class VerificationChecks
{
    public const string AppContract = "IntoChat.OS.Modules.Apps.IApp";
    private const string ReconcilerContract = "IntoChat.OS.Modules.Apps.IFeatureReconciler";

    // spans counts the spans named by its argument; null when the plan's spans cannot be read (a plan with spans then fails).
    // reconcile runs the feature reconciler before listing the apps: a fresh candidate's copied state needs it, a live OS does not.
    public static async Task<VerificationReport> Run(
        IMcpToolConnection server,
        string mcpBase,
        BrainId brain,
        string title,
        VerificationPlan plan,
        bool reconcile,
        Func<string, CancellationToken, Task<int>>? spans,
        ILogger log,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(plan);
        var clock = Stopwatch.StartNew();
        List<VerificationCheck> checks = [];
        try { await server.ConnectServer(new McpConnectionConfig($"{mcpBase.TrimEnd('/')}/brains/{brain.Value}/mcp", title), ct); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            log.LogWarning(error, "Connecting to {Title}'s MCP server failed.", title);
            checks.Add(new("connect", false, error.Message));
            return new([.. checks], clock.Elapsed);
        }

        try
        {
            foreach (var (name, run) in Checks(server, brain, plan, reconcile, spans))
            {
                VerificationCheck outcome;
                try
                {
                    var (passed, detail) = await run(ct);
                    outcome = new(name, passed, detail);
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    log.LogWarning(error, "{Title} verification check '{Check}' failed.", title, name);
                    outcome = new(name, false, error.Message);
                }

                checks.Add(outcome);
                if (!outcome.Passed) { break; }
            }
        }
        finally
        {
            try { await server.DisconnectServer(CancellationToken.None); }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                log.LogWarning(error, "Disconnecting {Title}'s MCP server failed.", title);
            }
        }

        return new([.. checks], clock.Elapsed);
    }

    private static IEnumerable<(string Name, Func<CancellationToken, Task<(bool Passed, string Detail)>> Run)> Checks(
        IMcpToolConnection server,
        BrainId brain,
        VerificationPlan plan,
        bool reconcile,
        Func<string, CancellationToken, Task<int>>? spans)
    {
        yield return ("context", async ct =>
        {
            var context = await server.Run("neurons_context", "{}", ct);
            if (context.IsError) { return (false, context.Text); }
            using var document = JsonDocument.Parse(context.Text);
            if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("brainId", out var id) || id.ValueKind != JsonValueKind.String)
            { return (false, $"no brainId in the answer: {context.Text}"); }
            var answered = id.GetString();
            return (answered == brain.Value, $"answers for brain '{answered}'");
        }
        );
        yield return ("activation", async ct =>
        {
            if (reconcile)
            {
                var body = JsonSerializer.Serialize(
                    new VerificationNeuronsCallPayload(ReconcilerContract, new NeuronId(brain, "apps.reconciler", "apps-reconciler").FullKey(), "Reconcile", "[]"),
                    VerificationPlanJson.Default.VerificationNeuronsCallPayload);
                var reconciled = await server.Run("neurons_call", body, ct);
                if (reconciled.IsError) { return (false, $"reconciling features failed: {reconciled.Text}"); }
            }
            var apps = await server.Run(
                "neurons_list",
                JsonSerializer.Serialize(new VerificationNeuronsListPayload(AppContract), VerificationPlanJson.Default.VerificationNeuronsListPayload),
                ct);
            return (!apps.IsError, apps.IsError ? apps.Text : "the brain lists its apps");
        }
        );
        foreach (var call in plan.Calls)
        {
            yield return ($"call {call.Contract} {call.Key} {call.Method}", async ct =>
            {
                using (var arguments = JsonDocument.Parse(call.Arguments))
                {
                    if (arguments.RootElement.ValueKind != JsonValueKind.Array) { return (false, $"arguments must be a JSON array: {call.Arguments}"); }
                }
                var body = JsonSerializer.Serialize(
                    new VerificationNeuronsCallPayload(call.Contract, call.Key, call.Method, call.Arguments),
                    VerificationPlanJson.Default.VerificationNeuronsCallPayload);
                var answer = await server.Run("neurons_call", body, ct);
                var passed = !answer.IsError && (call.Expected == "*" || answer.Text.Contains(call.Expected, StringComparison.Ordinal));
                return (passed, passed ? answer.Text : $"expected {call.Expected}; answered {answer.Text}");
            }
            );
        }
        foreach (var span in plan.Spans)
        {
            yield return ($"span {span}", async ct =>
            {
                if (spans is null) { return (false, "no span source to read"); }
                var count = await spans(span, ct);
                return (count > 0, $"{count} span(s)");
            }
            );
        }
    }
}

internal sealed record VerificationNeuronsCallPayload(string Contract, string Key, string Method, string Arguments);

internal sealed record VerificationNeuronsListPayload(string Contract);

[System.Text.Json.Serialization.JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[System.Text.Json.Serialization.JsonSerializable(typeof(VerificationNeuronsCallPayload))]
[System.Text.Json.Serialization.JsonSerializable(typeof(VerificationNeuronsListPayload))]
internal sealed partial class VerificationPlanJson : System.Text.Json.Serialization.JsonSerializerContext;
