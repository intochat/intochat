using System.Reflection;
using DigitalBrain.Access;
using DigitalBrain.Graph;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Runtime;

namespace IntoChat.OS.Modules.Apps;

public static class CatalogFamily
{
    public static IReadOnlyList<Type> Modules { get; } = [typeof(AppsModule), typeof(DiagnosticsModule), typeof(IntoChat.OS.Modules.UI.UiModule)];

    public static IReadOnlyList<Assembly> Assemblies { get; } = [.. Modules.Select(module => module.Assembly).Distinct()];

    public static TestOS RegisterCatalog(this TestOS os)
    {
        ArgumentNullException.ThrowIfNull(os);
        foreach (var module in Modules)
        {
            RegisterModule(os, module);
        }
        os.Register<TestMarketplaceNeuron>();
        return os;
    }

    [Neuron("apps.marketplace")]
    private sealed class TestMarketplaceNeuron : Neuron, IMarketplace
    {
        private readonly MarketplaceGrain _grain;
        private readonly ContextCallerAmbient _callerAmbient = new();

        public TestMarketplaceNeuron(IServiceProvider? services = null)
        {
            var catalog = services?.GetService<FeatureCatalog>();
            var time = services?.GetService<TimeProvider>();
            var cas = services?.GetService<IBrainCasStore>();
            var shippedSkills = services?.GetService<IEnumerable<ShippedSkillRegistration>>();
            _grain = new MarketplaceGrain(new InMemoryMarketplaceState(), catalog, _callerAmbient, time, cas, shippedSkills);
        }

        private MarketplaceGrain WithCaller()
        {
            _callerAmbient.Current = Context.Caller;
            return _grain;
        }

        public Task<MarketplaceListing[]> List() => WithCaller().List();
        public Task<MarketplaceListing?> Read(string publisher, string name) => WithCaller().Read(publisher, name);
        public Task Upsert(MarketplaceListing listing) => WithCaller().Upsert(listing);
        public Task Remove(string publisher, string name) => WithCaller().Remove(publisher, name);
        public Task<ExperienceManifest[]> ListExperiences() => WithCaller().ListExperiences();
        public Task<ExperienceBundle?> ReadExperience(string experienceId) => WithCaller().ReadExperience(experienceId);
        public Task UpsertExperience(ExperienceBundle bundle) => WithCaller().UpsertExperience(bundle);
        public Task RemoveExperience(string experienceId) => WithCaller().RemoveExperience(experienceId);
        public Task<SkillManifest[]> ListSkills() => WithCaller().ListSkills();
        public Task<SkillBundle?> ReadSkill(string skillId) => WithCaller().ReadSkill(skillId);
        public Task UpsertSkill(SkillBundle bundle) => WithCaller().UpsertSkill(bundle);
        public Task<KnowledgePackManifest[]> ListKnowledgePacks() => WithCaller().ListKnowledgePacks();
        public Task<KnowledgePackManifest?> ReadKnowledgePack(string packCid) => WithCaller().ReadKnowledgePack(packCid);
        public Task UpsertKnowledgePack(KnowledgePackManifest manifest) => WithCaller().UpsertKnowledgePack(manifest);
        public Task<PublicProfileMetadata?> ReadPublicProfile(string handle) => WithCaller().ReadPublicProfile(handle);
        public Task<PublicProfileMetadata[]> SearchPublicProfiles(string prefix, int take = 10) => WithCaller().SearchPublicProfiles(prefix, take);
        public Task UpsertPublicProfile(PublicProfileMetadata profile) => WithCaller().UpsertPublicProfile(profile);

        private sealed class ContextCallerAmbient : ICallerAmbient
        {
            public Caller? Current { get; set; }
        }

        private sealed class InMemoryMarketplaceState : IPersistentState<MarketplaceState>
        {
            public MarketplaceState State { get; set; } = new();
            public string Etag => "test";
            public bool RecordExists { get; private set; }
            public Task ClearStateAsync() { State = new(); RecordExists = false; return Task.CompletedTask; }
            public Task ReadStateAsync() => Task.CompletedTask;
            public Task WriteStateAsync() { RecordExists = true; return Task.CompletedTask; }
        }
    }

    private static readonly MethodInfo RegisterGeneric = typeof(TestOS)
        .GetMethods(BindingFlags.Public | BindingFlags.Instance)
        .Single(static m => m.Name == nameof(TestOS.Register) && m.IsGenericMethodDefinition && m.GetParameters().Length == 0);

    public static TestOS RegisterModule<TModule>(this TestOS os)
        => RegisterModule(os, typeof(TModule));

    public static TestOS RegisterModule(this TestOS os, Type moduleType)
    {
        ArgumentNullException.ThrowIfNull(os);
        ArgumentNullException.ThrowIfNull(moduleType);
        var prefix = moduleType.Namespace;
        foreach (var type in moduleType.Assembly.GetTypes())
        {
            if (type is not { IsAbstract: false, IsClass: true }
                || !typeof(Neuron).IsAssignableFrom(type)
                || !type.IsDefined(typeof(NeuronAttribute), inherit: false))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(prefix)
                && !string.Equals(type.Namespace, prefix, StringComparison.Ordinal)
                && !(type.Namespace?.StartsWith(prefix + ".", StringComparison.Ordinal) ?? false))
            {
                continue;
            }

            RegisterGeneric.MakeGenericMethod(type).Invoke(os, null);
        }

        return os;
    }
}
