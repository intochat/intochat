using System.Reflection;
using DigitalBrain;
using DigitalBrain.Components;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;

namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// Whether a compiled app's required host capabilities (neuron types) are available in the current runtime.
/// </summary>
public abstract record AppAvailability
{
    /// <summary>Every required slot's neuron type is hosted (or no host check was configured).</summary>
    public sealed record Ready : AppAvailability
    {
        public static readonly Ready Instance = new();
    }

    /// <summary>One or more required slots target neuron types that are not hosted in this runtime.</summary>
    public sealed record NeedsProvisioning(IReadOnlyList<string> MissingNeuronTypes) : AppAvailability;

    /// <summary>Evaluates whether <paramref name="appType"/> can activate on a host described by <paramref name="isNeuronTypeHosted"/>.</summary>
    public static AppAvailability Evaluate(
        Type appType,
        Func<string, bool>? isNeuronTypeHosted,
        Func<Type, bool>? isContractHosted = null)
    {
        ArgumentNullException.ThrowIfNull(appType);
        if (isNeuronTypeHosted is null && isContractHosted is null)
        {
            return Ready.Instance;
        }

        List<string>? missing = null;
        HashSet<string>? seen = null;

        void AddMissing(string? id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return;
            }

            missing ??= [];
            seen ??= new HashSet<string>(StringComparer.Ordinal);
            if (seen.Add(id))
            {
                missing.Add(id);
            }
        }

        var selfNeuronType = appType.GetCustomAttribute<NeuronAttribute>(inherit: false)?.Type
            ?? ComponentManifests.Of(appType)?.Id.Value;
        if (!string.IsNullOrWhiteSpace(selfNeuronType)
            && isNeuronTypeHosted is not null
            && !isNeuronTypeHosted(selfNeuronType))
        {
            AddMissing(selfNeuronType);
        }

        foreach (var react in appType.GetCustomAttributes<ReactsAttribute>(inherit: true))
        {
            var source = react.Source;
            if (source is null)
            {
                continue;
            }

            if (source.IsInterface)
            {
                var defaultNeuronType = DefaultNeuronTypeAttribute.Of(source);
                var contractHosted = isContractHosted?.Invoke(source);
                var neuronHosted = defaultNeuronType is not null ? isNeuronTypeHosted?.Invoke(defaultNeuronType) : null;
                if (contractHosted == false || (contractHosted is null && neuronHosted == false))
                {
                    AddMissing(defaultNeuronType ?? source.FullName ?? source.Name);
                }
            }
            else if (source.GetCustomAttribute<NeuronAttribute>(inherit: false) is { } sourceNeuron
                && isNeuronTypeHosted is not null
                && !isNeuronTypeHosted(sourceNeuron.Type))
            {
                AddMissing(sourceNeuron.Type);
            }
        }

        return missing is null ? Ready.Instance : new NeedsProvisioning(missing);
    }
}
