using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.Sdk.Sandbox.Wire;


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
    string? AppToken = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int HopCount = 0);

public sealed record DispatchAppResponse(
    bool Handled,
    string? ResultJson,
    string? UpdatedStateJson,
    string? UpdatedViewJson,
    string? Error = null);

public sealed record UnloadAppRequest(string BrainId, string AppKey);

public sealed record UnloadAppResponse(bool Unloaded, string BrainId, string AppKey);

public sealed record SandboxInvokeRequest(string Contract, string Method, string? Slot, string ArgsJson);

public sealed record SandboxInvokeResponse(string? ResultJson, string? Error = null);

public sealed record SandboxSignalRequest(
    string SignalName,
    string PayloadJson,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int HopCount = 0);

public sealed record SandboxLogRequest(string Message, DateTimeOffset TimestampUtc);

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

public sealed record VerifySkillWireRequest(
    string ScriptId,
    string CSharpSource,
    string FeatureText,
    string[]? SubscribedSignals = null);

[GenerateSerializer, Alias("sandbox.verify-skill-step-wire")]
public sealed record VerifySkillStepWire(
    [property: Id(0)] string Keyword,
    [property: Id(1)] string Text,
    [property: Id(2)] int LineNumber,
    [property: Id(3)] bool Passed,
    [property: Id(4)] double ElapsedMs,
    [property: Id(5)] string? FailureMessage = null);

[GenerateSerializer, Alias("sandbox.verify-skill-scenario-wire")]
public sealed record VerifySkillScenarioWire(
    [property: Id(0)] string ScenarioName,
    [property: Id(1)] bool Passed,
    [property: Id(2)] double ElapsedMs,
    [property: Id(3)] string? FailureMessage,
    [property: Id(4)] VerifySkillStepWire[] Steps,
    [property: Id(5)] string[] CausalTrace);

[GenerateSerializer, Alias("sandbox.verify-skill-wire-response")]
public sealed record VerifySkillWireResponse(
    [property: Id(0)] string ScriptId,
    [property: Id(1)] string FeatureName,
    [property: Id(2)] bool Passed,
    [property: Id(3)] int TotalCount,
    [property: Id(4)] int PassedCount,
    [property: Id(5)] int FailedCount,
    [property: Id(6)] double ElapsedMs,
    [property: Id(7)] string Summary,
    [property: Id(8)] VerifySkillScenarioWire[] Scenarios);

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
[JsonSerializable(typeof(SandboxSynapseWire))]
[JsonSerializable(typeof(SandboxSynapseWire[]))]
[JsonSerializable(typeof(SandboxSignalAckWire))]
[JsonSerializable(typeof(SandboxAskWireRequest))]
[JsonSerializable(typeof(SandboxImpulseWire))]
[JsonSerializable(typeof(SandboxImpulseWire[]))]
[JsonSerializable(typeof(SandboxLearnWireRequest))]
public sealed partial class SandboxWireJsonContext : JsonSerializerContext;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(UnitHostFrameRequest))]
[JsonSerializable(typeof(UnitHostFrameResponse))]
public sealed partial class UnitHostFrameJsonContext : JsonSerializerContext;
