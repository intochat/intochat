using IntoChat.Access;
using IntoChat.Brains;
using IntoChat.Capabilities.Secrets;
using IntoChat.Contracts;

namespace IntoChat.Host.Vault;

[Internal, NeuronAlias(IVault.Type), DefaultNeuronType(IVault.Type)]
[RequiresCapability(BrainCapability.DurableSecrets)]
public interface IVault
{
    const string Type = "identity.vault";
    static string Key(string principal) => "system/" + principal;
    static string ForBrain(string brainId) => "brain/" + brainId;
    static string ProviderSecret(string providerId) => "provider:" + providerId;
    Task<SecretRef> Set(string name, string label, string value);
    Task Remove(string name);
    Task<SecretMetadata[]> List();
    Task<string> Resolve(SecretRef secret);
    Task<string[]> Values();
    Task<long> Version();
}

[Signal("identity.vault-changed")]
public sealed record VaultChanged(string Name) : Signal;

[NeuronAlias("mydata.secret-metadata")]
public sealed record SecretMetadata(string Name, string Label, string? Tail, DateTimeOffset UpdatedAt);

[NeuronAlias("mydata.state")]
public sealed class VaultState
{
    public string Owner { get; set; } = "";
    public string WrappedOwnerKey { get; set; } = "";
    public Dictionary<string, SecretRecord> Fields { get; set; } = [];
    public long Version { get; set; }
}

[NeuronAlias("mydata.field-record")]
public sealed class SecretRecord
{
    public string FieldPath { get; set; } = "";
    public int Kind { get; set; }
    public bool IsSecret { get; set; }
    public string Label { get; set; } = "";
    public bool IsSet { get; set; }
    public string SealedValue { get; set; } = "";
    public string SealedSecret { get; set; } = "";
    public string? Tail { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
