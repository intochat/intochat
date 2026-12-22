using DigitalBrain;
using IntoChat.Confirmation;
using IntoChat.Modules.AI.Agents.Context;
using IntoChat.Modules.Apps;
using IntoChat.Modules.Apps.Debugger;
using IntoChat.Modules.Apps.Scripts;
using IntoChat.Modules.Apps.Social;
using IntoChat.Modules.Apps.Trace;
using IntoChat.Modules.Behaviors;
using IntoChat.Sandbox.Wire;
using Microsoft.Extensions.Logging;

namespace IntoChat.Apps.Creator;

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
    public ILogger Log => _app.Logger;

    public ISkill? Skill(string scriptId) => _app.Skill(scriptId);
    public IApp? AppByKey(string key) => _app.AppByKey(key);
    public BrainId BrainIdOf() => _app.BrainIdOf();
    public string BrainIdValue() => _app.TryBrainIdValue();
    public bool IsNonPersonCaller() => _app.IsNonPersonCaller();
    public string? CallerAccount() => _app.TryCallerAccount();
    public DateTimeOffset NowUtc() => _app.NowUtc();
}
