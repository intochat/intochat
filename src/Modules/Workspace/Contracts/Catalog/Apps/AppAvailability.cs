using System.Reflection;
using DigitalBrain;
using DigitalBrain.Components;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;

namespace IntoChat.OS.Modules.Apps;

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
        var selfNeuronType = appType.GetCustomAttribute<NeuronAttribute>(inherit: false)?.Type
            ?? ComponentManifests.Of(appType)?.Id.Value;
        if (!string.IsNullOrWhiteSpace(selfNeuronType) && isNeuronTypeHosted is not null && !isNeuronTypeHosted(selfNeuronType))
        {
            AddMissing(selfNeuronType, ref missing, ref seen);
        }
        foreach (var react in appType.GetCustomAttributes<ReactsAttribute>(inherit: true))
        {
            CheckReactSource(react.Source, isNeuronTypeHosted, isContractHosted, ref missing, ref seen);
        }
        return missing is null ? Ready.Instance : new NeedsProvisioning(missing);
    }

    private static void CheckReactSource(
        Type? source,
        Func<string, bool>? isNeuronTypeHosted,
        Func<Type, bool>? isContractHosted,
        ref List<string>? missing,
        ref HashSet<string>? seen)
    {
        if (source is null) { return; }
        if (source.IsInterface)
        {
            var defaultNeuronType = DefaultNeuronTypeAttribute.Of(source);
            var contractHosted = isContractHosted?.Invoke(source);
            var neuronHosted = defaultNeuronType is not null ? isNeuronTypeHosted?.Invoke(defaultNeuronType) : null;
            if (contractHosted == false || (contractHosted is null && neuronHosted == false))
            {
                AddMissing(defaultNeuronType ?? source.FullName ?? source.Name, ref missing, ref seen);
            }
            return;
        }
        if (source.GetCustomAttribute<NeuronAttribute>(inherit: false) is { } sourceNeuron
            && isNeuronTypeHosted is not null
            && !isNeuronTypeHosted(sourceNeuron.Type))
        {
            AddMissing(sourceNeuron.Type, ref missing, ref seen);
        }
    }

    private static void AddMissing(string? id, ref List<string>? missing, ref HashSet<string>? seen)
    {
        if (string.IsNullOrWhiteSpace(id)) { return; }
        missing ??= [];
        seen ??= new HashSet<string>(StringComparer.Ordinal);
        if (seen.Add(id)) { missing.Add(id); }
    }
}
