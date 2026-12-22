using System.Text.Json;

namespace IntoChat.OS.Host.Webhooks;

public sealed class TunnelSwitch
{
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

    public string HomeBrain { get; }

    public bool IsManaged { get; }

    public bool IsOn { get { lock (_gate) { return _on; } } }

    public event Action<bool>? Changed;

    public void Set(bool on)
    {
        if (IsManaged) { throw new InvalidOperationException("The webhooks tunnel is fixed by configuration (IntoChatOS:Webhooks:Tunnel)."); }
        lock (_gate)
        {
            if (_on == on) { return; }
            Write(_file, on);
            _on = on;
        }
        Changed?.Invoke(on);
    }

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
        System.IO.Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, on ? """{"on":true}""" : """{"on":false}""");
    }
}
