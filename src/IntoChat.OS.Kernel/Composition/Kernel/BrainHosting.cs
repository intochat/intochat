using IntoChat.OS.Capabilities.Storage;
using IntoChat.OS.Operations;
using IntoChat.OS.Host.Orleans;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Host.Modules;
using IntoChat.OS.Host.Persistence;
using IntoChat.OS.Kernel.Composition.Machine;
using IntoChat.OS.Kernel.Mcp.Tools;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Orleans.Configuration;
using Orleans.Versions.Compatibility;
using Orleans.Versions.Selector;

namespace IntoChat.OS.Kernel.Composition.Kernel;

public static class BrainHosting
{
    public static ISiloBuilder AddIntoChatOS(this ISiloBuilder silo)
        => silo.AddIntoChatOS([]);

    public static ISiloBuilder AddIntoChatOS(this ISiloBuilder silo, IEnumerable<IntoChat.OS.Modules.ModuleDescriptor> modules)
    {
        ArgumentNullException.ThrowIfNull(silo);
        var selected = modules.ToArray();
        _ = silo.Services.AddSingleton(provider => new ModuleInventory(selected, provider.GetService<IReadOnlyList<ModuleStatus>>()));
        silo.Services.TryAddSingleton<IntoChat.OS.Host.Http.Surface.IContractAssemblySource>(provider => provider.GetRequiredService<ModuleInventory>());
        foreach (var module in selected) { IntoChat.OS.Modules.ModuleDescriptorBinding.BindOptions(module, silo.Services); }
        _ = silo.Services.AddMachineId();
        silo.Services.TryAddSingleton(provider => new CompiledTypes(
            provider.GetRequiredService<ModuleInventory>(),
            provider.GetServices<IModuleTypeSource>()));
        silo.Services.TryAddSingleton<IReadOnlyList<IntoChat.OS.Limits.ActionDescriptor>>(_ =>
            [.. selected.SelectMany(static m => m.Actions)]);
        silo.Services.TryAddSingleton(TimeProvider.System);
        silo.Services.TryAddSingleton<IOperationHandler<WritePlan>, StorageWriteHandler>();
        _ = silo.UseIntoChatDigitalBrainRuntime(TrainingSignalsAndNeurons.RegisterJsonTypes);
        TrainingSignalsAndNeurons.RegisterNeurons(silo.Services);
        ConfigureOrleansPostgresIfConfigured(silo);
        ConfigureFiltersAndKernelObserver(silo);
        return silo;
    }

    private static void ConfigureOrleansPostgresIfConfigured(ISiloBuilder silo)
    {
        var pgConn = ResolvePostgresConnectionString(silo.Configuration);
        if (string.IsNullOrWhiteSpace(pgConn))
        {
            return;
        }

        OrleansPostgresSchemaInitializer.EnsureOrleansAndDigitalBrainSchemaAsync(pgConn).GetAwaiter().GetResult();
        _ = silo.UseIntoChatOrleansPostgres(pgConn, singleSiloLocal: false);
    }

    internal static string? ResolvePostgresConnectionString(IConfiguration configuration)
        => configuration.GetConnectionString("intochat-postgres")
            ?? configuration.GetConnectionString("postgres")
            ?? configuration["IntoChatOS:Storage:PostgresConnectionString"];

    private static void ConfigureFiltersAndKernelObserver(ISiloBuilder silo)
    {
        silo.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IIncomingGrainCallFilter, IntoChat.OS.Modules.Identity.Grants.SiloAccessCallFilter>());
        silo.Services.TryAddSingleton<OsKernel>();
        silo.Services.TryAddSingleton<IKernel>(sp => sp.GetRequiredService<OsKernel>());
        _ = silo.Services.Replace(ServiceDescriptor.Singleton<IntoChat.OS.Kernel.IBrainObserver>(sp => sp.GetRequiredService<OsKernel>()));
        _ = silo.Services.AddOptions<InstanceDirectoryOptions>().BindConfiguration(InstanceDirectoryOptions.Key)
            .Validate(options => options.Limit > 0, "The instance directory limit must be positive.").ValidateOnStart();
        _ = silo.Configure<GrainVersioningOptions>(options =>
        {
            options.DefaultCompatibilityStrategy = nameof(BackwardCompatible);
            options.DefaultVersionSelectorStrategy = nameof(LatestVersion);
        });
    }
}
