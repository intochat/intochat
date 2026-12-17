using System.Reflection;
using System.Text;
using DigitalBrain.Access;
using DigitalBrain.Confirmation;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Host.Surface;

[AttributeUsage(AttributeTargets.Interface, Inherited = false)]
public sealed class NeuronContractAttribute(string? alias = null) : Attribute
{
    public string? Alias { get; } = alias;
}

public sealed record DiscoveredContractMethod(
    string Name,
    string Signature,
    bool RequiresPersonApproval,
    string? ApprovalReason = null);

public sealed record DiscoveredNeuronContract(
    string Alias,
    string FullName,
    string ShortName,
    string? Namespace,
    string? DefaultNeuronType,
    string[] AllAliases,
    DiscoveredContractMethod[] Methods,
    bool IsSdkBuiltIn);
