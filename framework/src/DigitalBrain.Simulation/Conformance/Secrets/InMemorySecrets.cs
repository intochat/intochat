using System.Collections.Concurrent;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Modules;

namespace DigitalBrain.Testing.Conformance.Secrets;

public class InMemorySecrets(AmbientCallerScope? callers = null) : ISecrets
{
    private readonly AmbientCallerScope _callers = callers ?? new AmbientCallerScope();
    private readonly ConcurrentDictionary<string, string> _values = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> _log = new();
    private readonly ConcurrentDictionary<string, string> _named = new(StringComparer.Ordinal);
    private readonly KitSeal _seal = new();

    public ModuleDeclarations Declarations { get; init; } = ModuleDeclarations.None;

    public IReadOnlyList<string> Log => [.. _log];

    public void Provide(string name, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(value);
        _named[name] = value;
        _log.Enqueue($"provide {name}");
    }

    public SecretRef Put(string brainId, string name, string label, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(value);
        var reference = $"{brainId}/{name}";
        _values[reference] = value;
        _log.Enqueue($"set {reference}");
        return new SecretRef { Reference = reference, Label = label ?? "", Status = SecretStatus.Set };
    }

    public Task<SecretRef> Set(string name, string label, string value, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        OnCall(nameof(Set));
        return Task.FromResult(Put(_callers.Current.Brain.Value, name, label, value));
    }

    public Task Remove(string name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        cancellationToken.ThrowIfCancellationRequested();
        OnCall(nameof(Remove));
        var reference = $"{_callers.Current.Brain.Value}/{name}";
        _values.TryRemove(reference, out _);
        _log.Enqueue($"remove {reference}");
        return Task.CompletedTask;
    }

    public Task<string> Resolve(SecretRef secret, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(secret);
        cancellationToken.ThrowIfCancellationRequested();
        OnCall(nameof(Resolve));
        return Task.FromResult(secret.IsNamed ? ResolveNamed(secret.Reference) : ResolveStored(secret.Reference));
    }

    public Task<SealedSecret> Seal(string context, ReadOnlyMemory<byte> plaintext, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(context);
        cancellationToken.ThrowIfCancellationRequested();
        OnCall(nameof(Seal));
        _log.Enqueue($"seal {context}");
        return Task.FromResult(_seal.Seal(context, plaintext.Span));
    }

    public Task<byte[]> Open(string context, SealedSecret sealedSecret, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(context);
        ArgumentNullException.ThrowIfNull(sealedSecret);
        cancellationToken.ThrowIfCancellationRequested();
        OnCall(nameof(Open));
        var plaintext = _seal.Open(context, sealedSecret);
        _log.Enqueue(plaintext is null ? $"denied open {context}" : $"open {context}");
        return plaintext is null ? throw new SecretDenied(context) : Task.FromResult(plaintext);
    }

    public Task<SecretRef> Named(string name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        cancellationToken.ThrowIfCancellationRequested();
        OnCall(nameof(Named));
        RequireDeclared(name);
        var reference = SecretRef.NamedPrefix + name;
        return Task.FromResult(_named.ContainsKey(name)
            ? new SecretRef { Reference = reference, Label = name, Status = SecretStatus.Set }
            : SecretRef.Unset(reference, name));
    }

    protected virtual void OnCall(string member)
    {
    }

    private string ResolveNamed(string fullReference)
    {
        var named = fullReference[SecretRef.NamedPrefix.Length..];
        if (string.IsNullOrWhiteSpace(named)) { throw new SecretNotFound(fullReference); }
        RequireDeclared(named);
        _log.Enqueue($"resolve {fullReference}");
        return _named.TryGetValue(named, out var provided) ? provided : throw new SecretNotFound(named);
    }

    private string ResolveStored(string reference)
    {
        var slash = reference.IndexOf('/', StringComparison.Ordinal);
        var name = slash < 0 ? reference : reference[(slash + 1)..];
        if (string.IsNullOrWhiteSpace(name)) { throw new SecretNotFound(string.IsNullOrWhiteSpace(reference) ? "(empty)" : reference); }
        if (slash < 0 || !string.Equals(reference[..slash], _callers.Current.Brain.Value, StringComparison.Ordinal))
        {
            _log.Enqueue($"denied {reference}");
            throw new SecretDenied(name);
        }
        if (!_values.TryGetValue(reference, out var value))
        {
            _log.Enqueue($"not-found {reference}");
            throw new SecretNotFound(name);
        }
        _log.Enqueue($"resolve {reference}");
        return value;
    }

    private void RequireDeclared(string name)
    {
        var module = _callers.Current.Actor switch { Actor.Module m => m.Id, Actor.App a => a.Key, _ => null };
        if (Declarations.DeclaresSecret(module, name)) { return; }
        _log.Enqueue($"denied named {name} to {module ?? "(no module)"}");
        throw new SecretDenied(name);
    }
}
