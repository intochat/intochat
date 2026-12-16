using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.OS.Sandbox.Wire;

// The one Kernel <-> Sandbox wire. Both processes serialize these records through the contexts below;
// property names are the protocol, so renaming a positional parameter is a wire break.

public sealed record SandboxCommandDescriptor(string Name, string Description);

public sealed record DeployAppRequest(
    string BrainId,
    string AppKey,
    string Version,
    string Digest,
    string AssemblyBase64,
    string? StateJson = null,
    string? SettingsJson = null,
    string? KernelUrl = null,
    string? AppToken = null);

public sealed record DeployAppResponse(
    string BrainId,
    string AppKey,
    string Version,
    string Digest,
    string Title,
    string Summary,
    SandboxCommandDescriptor[] Commands,
    string[] Signals,
    string[] Schedules,
    string? InitialViewJson,
    string? StateJson = null);

public sealed record DispatchAppRequest(
    string BrainId,
    string AppKey,
    string Kind,
    string? Name = null,
    string? PayloadJson = null,
    string? StateJson = null,
    string? SettingsJson = null,
    string? KernelUrl = null,
    string? AppToken = null);

public sealed record DispatchAppResponse(
    bool Handled,
    string? ResultJson,
    string? UpdatedStateJson,
    string? UpdatedViewJson,
    string? Error = null);

public sealed record UnloadAppRequest(string BrainId, string AppKey);

public sealed record UnloadAppResponse(bool Unloaded, string BrainId, string AppKey);

// Edge callbacks the sandboxed app sends to the Kernel's /edge/sandbox gateway.
public sealed record SandboxInvokeRequest(string Contract, string Method, string? Slot, string ArgsJson);

public sealed record SandboxInvokeResponse(string? ResultJson, string? Error = null);

public sealed record SandboxSignalRequest(string SignalName, string PayloadJson);

public sealed record SandboxLogRequest(string Message, DateTimeOffset TimestampUtc);

// Out-of-process Roslyn C# behavior/package compilation wire (/compiler/compile inside IntoChat.OS.Sandbox).
public sealed record SourceFileEntry(string Path, string Code);

public sealed record CompileScriptWireRequest(
    string ScriptId,
    SourceFileEntry[] Files,
    bool IsPackage);

public sealed record CompileScriptWireResponse(
    bool Succeeded,
    string Sha256,
    string? AssemblyBase64,
    string[] ScopedContracts,
    string[] SubscribedSignals,
    string[] PersonOnlyCalls,
    string[] Errors);

// Out-of-process Jailed Fractal RuleExpression compilation & cached execution wire (/rules/evaluate inside IntoChat.OS.Sandbox).
public sealed record PlannedRuleCapabilityWire(string ToolOrContractName, string ArgumentsJson);

public sealed record EvaluateRuleWireRequest(
    string RuleId,
    string CSharpExpressionSource,
    long Seed,
    Dictionary<string, string> ContextBindings,
    string? Utterance = null,
    Dictionary<string, float>? ActiveFrontier = null,
    int TimeoutMs = 50,
    long MaxAllocatedBytes = 262_144);

public sealed record EvaluateRuleWireResponse(
    bool Succeeded,
    bool Abstained,
    string CompiledSha256,
    string? ResultValueJson,
    string? ResponseText,
    PlannedRuleCapabilityWire[] PlannedCalls,
    long ElapsedMicroseconds,
    long AllocatedBytes,
    string[] Errors);

// Out-of-process Reqnroll/Gherkin skill BDD verification wire (/skills/verify inside IntoChat.OS.Sandbox).
public sealed record VerifySkillWireRequest(
    string ScriptId,
    string CSharpSource,
    string FeatureText,
    string[]? SubscribedSignals = null);

public sealed record VerifySkillStepWire(
    string Keyword,
    string Text,
    int LineNumber,
    bool Passed,
    double ElapsedMs,
    string? FailureMessage = null);

public sealed record VerifySkillScenarioWire(
    string ScenarioName,
    bool Passed,
    double ElapsedMs,
    string? FailureMessage,
    VerifySkillStepWire[] Steps,
    string[] CausalTrace);

public sealed record VerifySkillWireResponse(
    string ScriptId,
    string FeatureName,
    bool Passed,
    int TotalCount,
    int PassedCount,
    int FailedCount,
    double ElapsedMs,
    string Summary,
    VerifySkillScenarioWire[] Scenarios);

// NDJSON frame the host writes to the --unit-host worker's stdin (ops, and replies to its callbacks).
public sealed record UnitHostFrameRequest(
    string Id,
    string Op,
    DeployAppRequest? Deploy = null,
    DispatchAppRequest? Dispatch = null,
    UnloadAppRequest? Unload = null,
    bool? Ok = null,
    int? StatusCode = null,
    SandboxInvokeResponse? InvokeResult = null,
    string? Error = null);

// NDJSON frame the --unit-host worker writes to stdout (op results, and edge callbacks to the host).
public sealed record UnitHostFrameResponse(
    string Id,
    bool Ok,
    string? Error = null,
    DeployAppResponse? Deploy = null,
    DispatchAppResponse? Dispatch = null,
    UnloadAppResponse? Unload = null,
    IReadOnlyDictionary<string, string>? EnvironmentSnapshot = null,
    int? ProcessId = null,
    string? CallbackKind = null,
    string? BrainId = null,
    string? AppKey = null,
    string? AppToken = null,
    SandboxInvokeRequest? Invoke = null,
    SandboxSignalRequest? Signal = null,
    SandboxLogRequest? Log = null);

// HTTP wire (worker /apps/* and Kernel /edge/sandbox/*): Web defaults, nulls written.
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(DeployAppRequest))]
[JsonSerializable(typeof(DeployAppResponse))]
[JsonSerializable(typeof(DispatchAppRequest))]
[JsonSerializable(typeof(DispatchAppResponse))]
[JsonSerializable(typeof(UnloadAppRequest))]
[JsonSerializable(typeof(UnloadAppResponse))]
[JsonSerializable(typeof(SandboxInvokeRequest))]
[JsonSerializable(typeof(SandboxInvokeResponse))]
[JsonSerializable(typeof(SandboxSignalRequest))]
[JsonSerializable(typeof(SandboxLogRequest))]
[JsonSerializable(typeof(SourceFileEntry))]
[JsonSerializable(typeof(CompileScriptWireRequest))]
[JsonSerializable(typeof(CompileScriptWireResponse))]
[JsonSerializable(typeof(PlannedRuleCapabilityWire))]
[JsonSerializable(typeof(EvaluateRuleWireRequest))]
[JsonSerializable(typeof(EvaluateRuleWireResponse))]
[JsonSerializable(typeof(VerifySkillWireRequest))]
[JsonSerializable(typeof(VerifySkillStepWire))]
[JsonSerializable(typeof(VerifySkillScenarioWire))]
[JsonSerializable(typeof(VerifySkillWireResponse))]
public sealed partial class SandboxWireJsonContext : JsonSerializerContext;

// --unit-host stdio wire: Web defaults, nulls omitted.
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(UnitHostFrameRequest))]
[JsonSerializable(typeof(UnitHostFrameResponse))]
public sealed partial class UnitHostFrameJsonContext : JsonSerializerContext;
