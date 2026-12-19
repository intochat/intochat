using DigitalBrain;
using DigitalBrain.Confirmation;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Debugger;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Apps.Social;
using IntoChat.OS.Modules.Apps.Trace;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Creator;

internal sealed class CreatorServices(CreatorApp app)
{
    private readonly CreatorApp _app = app;

    public IDebuggerReads? DebuggerReads => _app.DebuggerReads;
    public ITraceReader? TraceReader => _app.TraceReader;
    public IUiIntrospector? UiIntrospector => _app.UiIntrospector;
    public IBehaviorHost? BehaviorHost => _app.BehaviorHost;
    public IConfirmationRequests? ConfirmationRequests => _app.ConfirmationRequests;
    public IMarketplace? Marketplace => _app.Marketplace;
    public IExperienceStore? ExperienceStore => _app.ExperienceStore;
    public IPosts? Posts => _app.Posts;
    public IRoslynSandboxBridge? RoslynBridge => _app.RoslynBridge;
    public IRoslyn? Roslyn => _app.RoslynService;
    public ICodeGraph? CodeGraph => _app.CodeGraphService;
    public ILogger Log => _app.Logger;

    public ISkill? Skill(string scriptId) => _app.Skill(scriptId);
    public IApp? AppByKey(string key) => _app.AppByKey(key);
    public BrainId BrainIdOf() => _app.BrainIdOf();
    public string BrainIdValue() => _app.TryBrainIdValue();
    public bool IsNonPersonCaller() => _app.IsNonPersonCaller();
    public string? CallerAccount() => _app.TryCallerAccount();
    public DateTimeOffset NowUtc() => _app.NowUtc();
}
