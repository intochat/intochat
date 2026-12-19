using DigitalBrain.Access;
using DigitalBrain.Modules;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Runtime.Orleans.Access;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DigitalBrain.Runtime.Orleans.Capabilities;

public sealed partial class SecretsCapability : ISecrets
{
    private readonly ISecretVaultPort _port;
    private readonly ILogger _logger;
    private readonly ICallerAmbient _callers;

    public SecretsCapability(ISecretVaultPort port, ILogger<SecretsCapability>? logger = null, ICallerAmbient? callers = null)
    {
        ArgumentNullException.ThrowIfNull(port);
        _port = port;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
        _callers = callers ?? OrleansCallerAmbient.Instance;
    }

    public ModuleDeclarations Declarations { get; init; } = ModuleDeclarations.None;

    public async Task<SecretRef> Set(string name, string label, string value, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(value);
        var caller = Required();
        SecretVaultResult result;
        result = await _port.Set(name, label ?? "", value, cancellationToken).ConfigureAwait(false);

        switch (result.Status)
        {
            case SecretVaultStatus.Ok when result.Secret is not null:
                Stored(_logger, result.Secret.Reference, caller.For?.Principal ?? string.Empty);
                return result.Secret;
            case SecretVaultStatus.Denied:
                Refused(_logger, name, caller.For?.Principal ?? string.Empty);
                throw new SecretDenied(name);
            default:
                throw new InvalidOperationException($"secrets@1: the vault port answered {result} to set {name}.");
        }
    }

    public async Task Remove(string name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var caller = Required();
        SecretVaultStatus status;
        status = await _port.Remove(name, cancellationToken).ConfigureAwait(false);

        if (status == SecretVaultStatus.Denied)
        {
            Refused(_logger, name, caller.For?.Principal ?? string.Empty);
            throw new SecretDenied(name);
        }

        Removed(_logger, name, caller.For?.Principal ?? string.Empty);
    }

    public async Task<string> Resolve(SecretRef secret, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(secret);
        var caller = Required();
        var name = NameOf(secret);
        if (secret.IsNamed) { RequireDeclared(caller, name = secret.Reference[SecretRef.NamedPrefix.Length..]); }
        SecretVaultResult result;
        result = await _port.Resolve(secret, cancellationToken).ConfigureAwait(false);

        switch (result.Status)
        {
            case SecretVaultStatus.Ok when result.Value is not null:
                Resolved(_logger, secret.Reference, caller.For?.Principal ?? string.Empty);
                return result.Value;
            case SecretVaultStatus.Denied:
                Refused(_logger, name, caller.For?.Principal ?? string.Empty);
                throw new SecretDenied(name);
            default:
                throw new SecretNotFound(name);
        }
    }

    public async Task<SealedSecret> Seal(string context, ReadOnlyMemory<byte> plaintext, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(context);
        var caller = Required();
        SealedSecret? sealedSecret;
        sealedSecret = await _port.Seal(context, plaintext, cancellationToken).ConfigureAwait(false);

        if (sealedSecret is null)
        {
            Refused(_logger, context, caller.For?.Principal ?? string.Empty);
            throw new SecretDenied(context);
        }

        return sealedSecret;
    }

    public async Task<byte[]> Open(string context, SealedSecret sealedSecret, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(context);
        ArgumentNullException.ThrowIfNull(sealedSecret);
        var caller = Required();
        byte[]? plaintext;
        plaintext = await _port.Open(context, sealedSecret, cancellationToken).ConfigureAwait(false);

        if (plaintext is null)
        {
            Refused(_logger, context, caller.For?.Principal ?? string.Empty);
            throw new SecretDenied(context);
        }

        return plaintext;
    }

    public async Task<SecretRef> Named(string name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var caller = Required();
        RequireDeclared(caller, name);
        SecretVaultResult result;
        result = await _port.Named(name, cancellationToken).ConfigureAwait(false);
        switch (result.Status)
        {
            case SecretVaultStatus.Ok when result.Secret is not null:
                return result.Secret;
            case SecretVaultStatus.NotFound:
                return SecretRef.Unset(SecretRef.NamedPrefix + name, name);
            default:
                Refused(_logger, name, caller.For?.Principal ?? string.Empty);
                throw new SecretDenied(name);
        }
    }

    private Caller Required()
        => _callers.Current ?? throw new UnauthorizedAccessException($"{Capability.Secrets.V1Id}: the call carries no stamped caller.");

    private static string? ModuleOf(Caller caller) => caller.Actor switch
    {
        Actor.Module module => module.Id,
        Actor.App app => app.Key,
        _ => null,
    };

    private void RequireDeclared(Caller caller, string name)
    {
        if (Declarations.DeclaresSecret(ModuleOf(caller), name)) { return; }
        Refused(_logger, name, caller.For?.Principal ?? string.Empty);
        throw new SecretDenied(name);
    }

    private static string NameOf(SecretRef secret)
    {
        var reference = secret.Reference ?? "";
        var slash = reference.LastIndexOf('/');
        var name = slash < 0 ? reference : reference[(slash + 1)..];
        return string.IsNullOrWhiteSpace(name) ? "(empty)" : name;
    }

    [LoggerMessage(EventId = 5121, EventName = "SecretStored", Level = LogLevel.Debug, Message = "secrets@1 stored {Reference} for {Principal}.")]
    private static partial void Stored(ILogger logger, string reference, string principal);

    [LoggerMessage(EventId = 5122, EventName = "SecretRemoved", Level = LogLevel.Debug, Message = "secrets@1 removed {Name} for {Principal}.")]
    private static partial void Removed(ILogger logger, string name, string principal);

    [LoggerMessage(EventId = 5123, EventName = "SecretResolved", Level = LogLevel.Debug, Message = "secrets@1 resolved {Reference} for {Principal}.")]
    private static partial void Resolved(ILogger logger, string reference, string principal);

    [LoggerMessage(EventId = 5124, EventName = "SecretDenied", Level = LogLevel.Information, Message = "secrets@1 denied {Name} to {Principal}.")]
    private static partial void Refused(ILogger logger, string name, string principal);
}
