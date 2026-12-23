using IntoChat.Capabilities.Storage;
using IntoChat.Operations;
using IntoChat.Host.Orleans;
using IntoChat.Host.Kernel;
using IntoChat.Host.Modules;
using IntoChat.Host.Persistence;
using IntoChat.Kernel.Composition.Machine;
using IntoChat.Kernel.Mcp.Tools;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Orleans.Configuration;
using Orleans.Versions.Compatibility;
using Orleans.Versions.Selector;

namespace IntoChat.Kernel.Composition.Kernel;

public static class BrainHosting
{
    public static ISiloBuilder AddIntoChatOS(this ISiloBuilder silo)
        => silo.AddIntoChatOS([]);

    public static ISiloBuilder AddIntoChatOS(this ISiloBuilder silo, IEnumerable<IntoChat.Modules.ModuleDescriptor> modules)
    {
        ArgumentNullException.ThrowIfNull(silo);
        var selected = modules.ToArray();
        _ = silo.Services.AddSingleton(provider => new ModuleInventory(selected, provider.GetService<IReadOnlyList<ModuleStatus>>()));
        silo.Services.TryAddSingleton<IntoChat.Host.Http.Surface.IContractAssemblySource>(provider => provider.GetRequiredService<ModuleInventory>());
        foreach (var module in selected) { IntoChat.Modules.ModuleDescriptorBinding.BindOptions(module, silo.Services); }
        _ = silo.Services.AddMachineId();
        silo.Services.TryAddSingleton(provider => new CompiledTypes(
            provider.GetRequiredService<ModuleInventory>(),
            provider.GetServices<IModuleTypeSource>()));
        silo.Services.TryAddSingleton<IReadOnlyList<IntoChat.Limits.ActionDescriptor>>(_ =>
            [.. selected.SelectMany(static m => m.Actions)]);
        silo.Services.TryAddSingleton(TimeProvider.System);
        silo.Services.TryAddSingleton<IOperationDriverLifetime, HostInstanceLifetime>();
        silo.Services.TryAddSingleton<IOperationHandler<WritePlan>, StorageWriteHandler>();
        silo.Services.AddOptions<Orleans.Hosting.ReminderOptions>().Configure<IConfiguration>((options, configuration) =>
        {
            var period = configuration.GetValue<TimeSpan?>(IntoChat.Modules.Time.TimeHosting.MinimumReminderPeriodKey);
            if (period is { } value && value > TimeSpan.Zero) { options.MinimumReminderPeriod = value; }
        });
        SovereignStorageHosting.ConfigureSovereignOrleansStores(silo.Services, silo.Configuration);
        _ = silo.UseIntoChatDigitalBrainRuntime(TrainingSignalsAndNeurons.RegisterJsonTypes);
        TrainingSignalsAndNeurons.RegisterNeurons(silo.Services);
        ConfigureOrleansPostgresIfConfigured(silo);
        ConfigureFiltersAndKernelObserver(silo);
        return silo;
    }

    private static void ConfigureOrleansPostgresIfConfigured(ISiloBuilder silo)
    {
        var pgConn = ResolvePostgresConnectionString(silo.Configuration);
        if (!string.IsNullOrWhiteSpace(pgConn))
        {
            OrleansPostgresSchemaInitializer.EnsureOrleansAndDigitalBrainSchemaAsync(pgConn).GetAwaiter().GetResult();
            _ = silo.UseIntoChatOrleansPostgres(pgConn, singleSiloLocal: false);
            return;
        }

        var home = silo.Services.LastOrDefault(static d => d.ServiceType == typeof(IntoChat.Host.Strategies.SovereignHome) && !d.IsKeyedService)?.ImplementationInstance as IntoChat.Host.Strategies.SovereignHome
            ?? IntoChat.Host.Strategies.SovereignHome.Resolve(silo.Configuration);
        if (home.IsInMemory || string.Equals(silo.Configuration["IntoChatOS:Storage:UseInMemory"], "true", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var embeddedPg = EmbeddedPostgresRuntime.StartAsync(home, silo.Configuration).GetAwaiter().GetResult();
        var dataSource = Npgsql.NpgsqlDataSource.Create(embeddedPg.ConnectionString);
        _ = silo.Services.AddSingleton(embeddedPg);
        OrleansPostgresSchemaInitializer.EnsureOrleansAndDigitalBrainSchemaAsync(dataSource).GetAwaiter().GetResult();
        _ = silo.UseIntoChatOrleansPostgres(embeddedPg.ConnectionString, singleSiloLocal: embeddedPg.IsEmbedded, sharedDataSource: dataSource);
    }

    internal static string? ResolvePostgresConnectionString(IConfiguration configuration)
        => configuration.GetConnectionString("intochat-postgres")
            ?? configuration.GetConnectionString("postgres")
            ?? configuration["IntoChatOS:Storage:PostgresConnectionString"];

    private static void ConfigureFiltersAndKernelObserver(ISiloBuilder silo)
    {
        silo.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IIncomingGrainCallFilter, IntoChat.Modules.Identity.Hosting.SiloAccessCallFilter>());
        silo.Services.TryAddSingleton<OsKernel>();
        silo.Services.TryAddSingleton<IKernel>(sp => sp.GetRequiredService<OsKernel>());
        _ = silo.Services.Replace(ServiceDescriptor.Singleton<IntoChat.Kernel.IBrainObserver>(sp => sp.GetRequiredService<OsKernel>()));
        _ = silo.Services.AddOptions<InstanceDirectoryOptions>().BindConfiguration(InstanceDirectoryOptions.Key)
            .Validate(options => options.Limit > 0, "The instance directory limit must be positive.").ValidateOnStart();
        _ = silo.Configure<GrainVersioningOptions>(options =>
        {
            options.DefaultCompatibilityStrategy = nameof(BackwardCompatible);
            options.DefaultVersionSelectorStrategy = nameof(LatestVersion);
        });
    }
}
