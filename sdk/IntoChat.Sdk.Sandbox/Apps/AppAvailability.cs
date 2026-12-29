using System.Reflection;
using IntoChat.Neurons;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;

namespace IntoChat.Sdk.Sandbox.Apps;

public abstract record AppAvailability
{
    public sealed record Ready : AppAvailability
    {
        public static readonly Ready Instance = new();
    }

    public sealed record NeedsProvisioning(IReadOnlyList<string> MissingNeuronTypes) : AppAvailability;

    public static AppAvailability Evaluate(
        Type appType,
        Func<string, bool>? isNeuronTypeHosted,
        Func<Type, bool>? isContractHosted = null)
    {
        ArgumentNullException.ThrowIfNull(appType);
        if (isNeuronTypeHosted is null && isContractHosted is null) { return Ready.Instance; }
        List<string>? missing = null;
        HashSet<string>? seen = null;
        var selfNeuronType = appType.GetCustomAttribute<NeuronAttribute>(inherit: false)?.Type;
        if (!string.IsNullOrWhiteSpace(selfNeuronType) && isNeuronTypeHosted is not null && !isNeuronTypeHosted(selfNeuronType))
        {
            AddMissing(selfNeuronType, ref missing, ref seen);
        }
        return missing is null ? Ready.Instance : new NeedsProvisioning(missing);
    }

    private static void AddMissing(string? id, ref List<string>? missing, ref HashSet<string>? seen)
    {
        if (string.IsNullOrWhiteSpace(id)) { return; }
        missing ??= [];
        seen ??= new HashSet<string>(StringComparer.Ordinal);
        if (seen.Add(id)) { missing.Add(id); }
    }
}
