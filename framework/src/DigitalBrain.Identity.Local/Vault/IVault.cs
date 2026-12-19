using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Contracts;

namespace DigitalBrain.Identity.Local.Vault;

[Internal, NeuronAlias(IVault.Type), DefaultNeuronType(IVault.Type)]
[RequiresCapability(BrainCapability.DurableSecrets)]
public interface IVault
{
    public const string Type = "identity.vault";
    public static string Key(string principal) => "system/" + principal;
    Task<SecretRef> Set(string name, string label, string value);
    Task Remove(string name);
    Task<string> Resolve(SecretRef secret);
    Task<string[]> Values();
}

[Signal("identity.vault-changed")]
public sealed record VaultChanged(string Name) : Signal;

[NeuronAlias("mydata.state")]
public sealed class VaultState
{
    public string Owner { get; set; } = "";
    public string WrappedOwnerKey { get; set; } = "";
    public Dictionary<string, SecretRecord> Fields { get; set; } = [];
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
}
