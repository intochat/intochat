using System.Text.Json;

namespace IntoChat.OS.Host.Webhooks;

// Whether this machine may open a public tunnel to its hooks listener (never its edge). The owner's decision for #848: a local
// install opens it automatically once GitHub or Linear is connected, and a person can switch it off in Settings > Connections;
// IntoChatOS:Webhooks:Tunnel fixes it instead (managed). The choice is kept in a small file beside the tunnel binary, so it
// survives restarts and belongs to the machine, not a brain.
public sealed class TunnelSwitch
{
    // The default when neither configuration nor a person has chosen: on, so connecting GitHub or Linear brings live updates.
    public const bool DefaultOn = true;

    private readonly Lock _gate = new();
    private readonly string? _file;
    private bool _on;

    public TunnelSwitch(bool? managed, string? file, string homeBrain = Configuration.IntoChatOSNames.DefaultOwnerBrainId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(homeBrain);
        IsManaged = managed is not null;
        HomeBrain = homeBrain;
        _file = file;
        _on = managed ?? Read(file) ?? DefaultOn;
    }

    // The install's home brain: its owner is the machine's owner, who alone flips the switch (WebhooksTunnelOwner).
    public string HomeBrain { get; }

    // True when configuration fixes the switch; Settings shows it as managed and Set is refused.
    public bool IsManaged { get; }

    public bool IsOn { get { lock (_gate) { return _on; } } }

    public event Action<bool>? Changed;

    public void Set(bool on)
    {
        if (IsManaged) { throw new InvalidOperationException("The webhooks tunnel is fixed by configuration (IntoChatOS:Webhooks:Tunnel)."); }
        lock (_gate)
        {
            if (_on == on) { return; }
            // The choice is written first: a write that fails leaves the switch as it was, never on without a record.
            Write(_file, on);
            _on = on;
        }

        Changed?.Invoke(on);
    }

    // Resolves when the switch is on; cancelled with the token.
    public Task WhenOnAsync(CancellationToken cancellationToken)
    {
        var on = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Turned(bool value) { if (value) { on.TrySetResult(); } }
        Changed += Turned;
        if (IsOn) { on.TrySetResult(); }
        return on.Task.WaitAsync(cancellationToken).ContinueWith(task =>
        {
            Changed -= Turned;
            return task;
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default).Unwrap();
    }

    private static bool? Read(string? file)
    {
        if (file is null || !File.Exists(file)) { return null; }
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(file));
            return document.RootElement.TryGetProperty("on", out var on) && on.ValueKind is JsonValueKind.True or JsonValueKind.False ? on.GetBoolean() : null;
        }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    private static void Write(string? file, bool on)
    {
        if (file is null) { return; }
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, on ? """{"on":true}""" : """{"on":false}""");
    }
}
