using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Host;
using IntoChat.Invocation;
using IntoChat.Modules.Invites.Contracts;
using IntoChat.Rules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Modules.Identity.Codes;

internal static class CodesBridgeRegistration
{
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Register()
    {
        ContractGrainBridge.Register<ICodeIndex>(
            ICodeIndex.Type,
            siloResolver: null,
            inMemoryFactory: static (sp, id) => new CodeIndexNeuron(id, sp));
        ContractGrainBridge.Register<ICodeKey>(
            ICodeKey.Type,
            siloResolver: null,
            inMemoryFactory: static (sp, id) => new CodeKeyNeuron(id, sp, sp.GetService<IConfiguration>()));
    }
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(CodeIndexRecord))]
[JsonSerializable(typeof(CodeKeyRecord))]
[JsonSerializable(typeof(CodeTarget))]
internal sealed partial class CodesJson : JsonSerializerContext;

internal sealed class CodeIndexRecord
{
    [JsonPropertyName("circleBrainId")]
    public string Brain { get; set; } = "";

    [JsonPropertyName("inviteId")]
    public string Reference { get; set; } = "";

    public DateTimeOffset ExpiresAt { get; set; }

    public CodePurpose Purpose { get; set; } = CodePurpose.Legacy;

    public bool Spent { get; set; }
}

internal sealed class CodeKeyRecord
{
    public byte[] Key { get; set; } = [];
}

internal sealed record InviteCodeIsAvailable(CodeIndexRecord? Held) : Rule("circles.invite-code-available")
{
    public override bool Broken => Held is not null;
    public override string Message => "This invite code is already in use.";
}

internal sealed record InviteHmacKeyIsLongEnough(int Length) : Rule("circles.invite-hmac-key-length")
{
    public override bool Broken => Length < 32;
    public override string Message => $"{ICodeKey.Configuration} must be at least 32 bytes.";
}

[IntoChat.Neurons.Neuron(ICodeIndex.Type)]
internal sealed class CodeIndexNeuron(NeuronId id, IServiceProvider services)
    : OsStateServiceBase<CodeIndexRecord>(id, services), ICodeIndex
{
    private CodeIndexRecord? Record => State.ExpiresAt == default ? null : State;

    public async Task Bind(CodePurpose purpose, string brain, string reference, DateTimeOffset expiresAt)
    {
        await Check("Bind", new InviteCodeIsAvailable(Record));
        await Store(new CodeIndexRecord
        {
            Brain = brain,
            Reference = reference,
            ExpiresAt = expiresAt,
            Purpose = purpose,
            Spent = false,
        });
    }

    public Task<CodeTarget?> Resolve(CodePurpose purpose)
    {
        if (Record is not { } record
            || purpose == CodePurpose.Legacy
            || record.Purpose == CodePurpose.Legacy
            || record.Purpose != purpose
            || record.Spent
            || Clock.GetUtcNow() >= record.ExpiresAt)
        {
            return Task.FromResult<CodeTarget?>(null);
        }

        return Task.FromResult<CodeTarget?>(new CodeTarget(new BrainId(record.Brain), record.Reference, record.ExpiresAt));
    }

    public Task<CodeTarget?> Lookup(CodePurpose purpose)
    {
        if (Record is not { } record
            || purpose == CodePurpose.Legacy
            || record.Purpose == CodePurpose.Legacy
            || record.Purpose != purpose)
        {
            return Task.FromResult<CodeTarget?>(null);
        }

        return Task.FromResult<CodeTarget?>(new CodeTarget(new BrainId(record.Brain), record.Reference, record.ExpiresAt));
    }

    public async Task Spend()
    {
        if (Record is not { } record || record.Spent) { return; }
        await Store(new CodeIndexRecord
        {
            Brain = record.Brain,
            Reference = record.Reference,
            ExpiresAt = record.ExpiresAt,
            Purpose = record.Purpose,
            Spent = true,
        });
    }
}

[IntoChat.Neurons.Neuron(ICodeKey.Type)]
internal sealed class CodeKeyNeuron(NeuronId id, IServiceProvider services, IConfiguration? configuration = null)
    : OsStateServiceBase<CodeKeyRecord>(id, services), ICodeKey
{
    private CodeKeyRecord Record => State;

    public async Task<byte[]> Get()
    {
        if (configuration?[ICodeKey.Configuration] is { Length: > 0 } configured)
        {
            var key = Convert.FromBase64String(configured);
            await Check("Get", new InviteHmacKeyIsLongEnough(key.Length));
            return key;
        }

        if (Record.Key.Length == 0)
        {
            var next = new CodeKeyRecord { Key = RandomNumberGenerator.GetBytes(32) };
            await Store(next);
            return next.Key;
        }

        return Record.Key;
    }
}
