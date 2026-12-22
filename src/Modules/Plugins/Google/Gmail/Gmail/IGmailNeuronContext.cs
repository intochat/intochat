using IntoChat.Access;
using IntoChat.Capabilities.Connections;
using IntoChat.Limits;
using IntoChat.Neurons;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.Google.Gmail;

internal interface IGmailNeuronContext
{
    IServiceProvider Services { get; }
    IGmailApi Api { get; }
    IPolicies Policies { get; }
    ILogger Logger { get; }
    GmailState Snapshot { get; }
    string BrainId { get; }
    string FullKey { get; }
    bool IsGrantReady { get; }
    TimeProvider Clock { get; }
    IReminders Reminders { get; }
    string CallerScope { get; }
    Caller RequireCaller();
    Task EnsureGrantBindingAsync();
    GmailFailure? GrantFailure(bool compose = false);
    Task SaveStateAsync(Action<GmailState> change);
    Task SaveStateTransformAsync(Func<GmailState, GmailState> change);
    Task MarkFailingAsync(string reason);
    Task MarkExpiredAsync(string reason);
    Task DispatchWakeupAsync(MailReceived signal);
    Task<string> PayerAccountAsync();
    IDisposable EnterGoogleTrace(string payer);
    GoogleCallContext NewCallContext(string? invocationId = null);
    Task<T> UseCredentialAsync<T>(Func<Credential, CancellationToken, Task<T>> action, CancellationToken ct);
    Task<string?> ReadPubSubTopicAsync(CancellationToken ct);
    Task DispatchLifecycleRunAsync(IntoChat.Capabilities.Compute.Trace? trace, Func<Task> action);
}
