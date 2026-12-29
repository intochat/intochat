using System.Reflection;
using System.Runtime.CompilerServices;
using IntoChat;
using IntoChat.Access;
using IntoChat.Contracts;
using IntoChat.Invocation;
using IntoChat.Rules;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;

namespace IntoChat.Sdk.Orleans;

public static class NeuronAuthorityExtensions
{
    [ModuleInitializer]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2255:The 'ModuleInitializer' attribute should not be used in libraries", Justification = "Registers in-memory Neuron test context attachment hook for IntoChat.Sdk.Orleans.")]
    internal static void RegisterInMemoryNeuronAttacher()
    {
        ContractGrainBridge.InMemoryNeuronAttacher = static (instance, id, services) =>
        {
            if (instance is Neuron neuron)
            {
                neuron.AttachTestContext(id, services);
            }
        };
    }
    extension(Neuron neuron)
    {
        public Caller? CurrentCaller()
            => OrleansCallerAmbient.Instance.Current;

        public Caller? Caller
            => OrleansCallerAmbient.Instance.Current;

        public Caller RequireCaller()
            => neuron.CurrentCaller()
                ?? throw new UnauthorizedAccessException($"{neuron.Id}: call carries no authenticated caller.");

        public Caller RequireSameBrain(Func<UnauthorizedAccessException>? refused = null)
        {
            if (neuron.CurrentCaller() is not { } caller)
            {
                throw refused?.Invoke() ?? new UnauthorizedAccessException($"{neuron.Id}: call carries no authenticated caller.");
            }

            return caller.Brain == neuron.Id.Brain
                ? caller
                : throw refused?.Invoke() ?? new UnauthorizedAccessException($"{neuron.Id}: caller of brain '{caller.Brain}' is denied.");
        }

        public bool IsSameBrainCaller()
            => neuron.CurrentCaller() is { } caller && caller.Brain == neuron.Id.Brain;

        public Task CheckAsync(string operation, params Rule[] rules)
        {
            if (IntoChat.Rules.Rules.Judge(operation, rules) is not { } rejected) { return Task.CompletedTask; }
            throw new RuleViolationException(rejected);
        }

        public Task Check(string operation, params Rule[] rules)
            => neuron.CheckAsync(operation, rules);

        public bool HasContract(string alias) => ContractGrainBridge.IsRegistered(alias);

        public bool HasContract<TContract>(string alias) where TContract : class => ContractGrainBridge.IsRegistered<TContract>(alias);

        public bool Implements<TContract>(NeuronId id) where TContract : class
            => id.Brain == neuron.Id.Brain && ContractGrainBridge.IsRegistered<TContract>(id.Type);

        public NeuronId PeerId<T>(string key = "default") where T : class
            => new(
                neuron.Id.Brain,
                PlainNeuronContracts.TypeOf(typeof(T))
                    ?? typeof(T).GetCustomAttribute<NeuronAliasAttribute>(inherit: false)?.Alias
                    ?? typeof(T).Name,
                key);
    }
}
