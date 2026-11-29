using System.Globalization;
using DigitalBrain.Modules.Configuration;
using IntoChat.OS.Modules.Microsoft.Azure;
using IntoChat.OS.Host.Configuration;

namespace IntoChat.OS.Kernel.Install;

// The ordered specs of the OS foundation (the OS silo, its storage, vault and identity):
// resource group, identity, logs, storage, vault, environment, grants, secret, then the OS app.
public static class InstallPlan
{
    public const string MasterKeySecret = "master-key";
    public const string PostgresPasswordSecret = "postgres-admin-password";
    public const string PostgresConnectionSecret = "postgres-connectionstring";
    // Legacy Key Vault secret names retained strictly for backward-compatible fallback reading on existing vaults.
    public const string DbConnectionSecret = "db-connection";
    public const string LegacyPostgresConnectionSecret = "postgres-connection-string";
    public const string FoundryEndpointVariable = "IntoChatOS__Modules__ai__Options__AzureFoundry__Endpoint";
    public const string SandboxUrlVariable = "IntoChatOS__Modules__sandbox__Options__Url";
    public const string SandboxKernelCallbackUrlVariable = "IntoChatOS__Modules__sandbox__Options__KernelCallbackUrl";
    public const string CandidateHostModeVariable = "IntoChatOS__Modules__aspire__Options__CandidateHostMode";
    public const string AcaJobSubscriptionIdVariable = "IntoChatOS__Modules__aspire__Options__AcaJob__SubscriptionId";
    public const string AcaJobResourceGroupVariable = "IntoChatOS__Modules__aspire__Options__AcaJob__ResourceGroup";
    public const string AcaJobNameVariable = "IntoChatOS__Modules__aspire__Options__AcaJob__JobName";
    public const string AcaJobCpuVariable = "IntoChatOS__Modules__aspire__Options__AcaJob__Cpu";
    public const string AcaJobMemoryVariable = "IntoChatOS__Modules__aspire__Options__AcaJob__Memory";
    public const string AcaJobParallelismVariable = "IntoChatOS__Modules__aspire__Options__AcaJob__Parallelism";
    public const string AcaJobReplicaTimeoutSecondsVariable = "IntoChatOS__Modules__aspire__Options__AcaJob__ReplicaTimeoutSeconds";
    public const string GhcrTokenSecret = "ghcr-read-token";
    public const string SandboxEnrollKeySecret = "sandbox-enroll-key";
    public const string GhcrServer = "ghcr.io";
    public const string BrainLogShare = "brainlog";
    // The Cloud app's own brain-log share: the cloud is a separate Orleans cluster with its own storage namespace.
    public const string CloudBrainLogShare = "brainlog-cloud";
    public const string Owner = "os";
    // The only port an app publishes. No OS host is an Orleans cluster client, so no Orleans gateway port is published, and the
    // silo port is never mapped (a Container Apps port mapping is load-balanced, while silos reach each other's own addresses).
    public const int HttpPort = 8080;

    private const string KeyVaultSecretsOfficer = "b86a8fe4-44ce-4948-aee5-eccb2c155cd7";
    private const string KeyVaultSecretsUser = "4633458b-17de-408a-b874-0445c86b69e6";
    private const string AcrPull = "7f951dda-4ed3-4680-a7ca-43fe172d538d";
    private const string StorageBlobDataContributor = "ba92f5b4-2d11-453d-a403-e96b0029c9fe";
    private const string StorageTableDataContributor = "0a9a7e1f-b9d0-4cc4-a60d-0319b160aaa3";
    public const string CognitiveServicesOpenAIUser = "5e0bd9bd-7b93-4f28-af87-19fc36ad61bd";
    public const string CognitiveServicesUser = "a97b65f3-24c7-4388-baec-2e87135dc908";
    public const string Contributor = "b24988ac-6180-42a0-ab88-20f7382dd24c";
    private const string BrainLogVolume = "brainlog";
    private const int AppUid = 1654;
    private const int AppGid = 1654;

    public static ResourceSpec[] Build(InstallConfig config) => Build(config, new Dictionary<string, string>(), []);

    // Everything the OS app runs on: its resources, without the app(s) or optional cloud devslot job themselves.
    public static ResourceSpec[] Foundation(InstallConfig config)
        => [.. Build(config).Where(static spec => spec is not ContainerAppSpec and not ContainerAppsJobSpec)];

    // The OS app, with the variables and secrets the module deployments asked for.
    public static ContainerAppSpec OsApp(InstallConfig config, IReadOnlyDictionary<string, string> variables, IReadOnlyList<KeyVaultSecretRef> secrets) =>
        Build(config, variables, secrets).OfType<ContainerAppSpec>().First(spec => string.Equals(spec.Name, config.Validated().OsName, StringComparison.Ordinal));

    // Optional separate Cloud container app: the same environment, vault and storage account, but its own Orleans cluster and storage namespace.
    public static ContainerAppSpec? CloudApp(InstallConfig config, IReadOnlyDictionary<string, string> variables, IReadOnlyList<KeyVaultSecretRef> secrets) =>
        Build(config, variables, secrets).OfType<ContainerAppSpec>().FirstOrDefault(spec => string.Equals(spec.Name, config.Validated().CloudName, StringComparison.Ordinal));

    // Optional separate Sandbox container app (internal ingress, scaling to 0 when idle).
    public static ContainerAppSpec? SandboxApp(InstallConfig config, IReadOnlyDictionary<string, string> variables, IReadOnlyList<KeyVaultSecretRef> secrets) =>
        Build(config, variables, secrets).OfType<ContainerAppSpec>().FirstOrDefault(spec => string.Equals(spec.Name, config.Validated().SandboxName, StringComparison.Ordinal));

    // Optional Cloud Devcontainer ACA Consumption Job (intochat-{env}-devslot): Manual trigger, €0 idle, zero cluster secrets.
    public static ContainerAppsJobSpec? DevSlotJob(InstallConfig config) =>
        Build(config).OfType<ContainerAppsJobSpec>().FirstOrDefault(spec => string.Equals(spec.Name, config.Validated().DevSlotJobName, StringComparison.Ordinal));

    public static FoundationRefs Refs(InstallConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var c = config.Validated();
        var group = c.GroupName;
        ResourceRef Ref(string kind, string name) => new(ResourceIds.For(c.Subscription, kind, group, name), kind, name, group);
        return new FoundationRefs(
            Ref(ResourceKinds.ResourceGroup, group),
            Ref(ResourceKinds.Identity, c.IdentityName),
            Ref(ResourceKinds.ManagedEnvironment, c.EnvironmentName),
            Ref(ResourceKinds.StorageAccount, c.StorageName),
            Ref(ResourceKinds.KeyVault, c.VaultName),
            c.LoginServer,
            c.Registry.Enabled ? Ref(ResourceKinds.Registry, c.RegistryName) with { Endpoint = c.LoginServer } : null,
            c.Postgres.Enabled ? Ref(ResourceKinds.Postgres, c.PostgresName) with { Endpoint = PostgresHost(c) } : null);
    }

    public static string PostgresHost(InstallConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return config.PostgresName + ".postgres.database.azure.com";
    }

    public static string FoundryEndpoint(InstallConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return $"https://{config.FoundryName}.services.ai.azure.com/";
    }

    private static ResourceSpec[] Build(InstallConfig config, IReadOnlyDictionary<string, string> extraVariables, IReadOnlyList<KeyVaultSecretRef> extraSecrets)
    {
        ArgumentNullException.ThrowIfNull(config);
        var c = config.Validated();
        var group = c.GroupName;
        var identity = c.IdentityName;
        var workspace = c.LogsName;
        var account = c.StorageName;
        var vault = c.VaultName;
        var environment = c.EnvironmentName;
        var app = c.OsName;
        var registry = c.RegistryName;
        var grainState = "grainstate-" + c.StorageFormat;
        var lease = "brainlease-" + c.StorageFormat;
        var withCloud = !string.IsNullOrWhiteSpace(c.CloudImage);
        var cloud = CloudNamespace(c);
        var scopePrefix = $"/subscriptions/{c.Subscription}/resourceGroups/{group}/providers";
        var vaultScope = $"{scopePrefix}/Microsoft.KeyVault/vaults/{vault}";
        var accountScope = $"{scopePrefix}/Microsoft.Storage/storageAccounts/{account}";
        var registryScope = $"{scopePrefix}/Microsoft.ContainerRegistry/registries/{registry}";

        T In<T>(T spec) where T : ResourceSpec => spec with { ResourceGroup = group, Location = c.Location, Env = c.Env, Owner = Owner };
        RoleGrantSpec Grant(string name, string role, string scope) =>
            In(new RoleGrantSpec { Name = $"{app}-{name}", Principal = identity, RoleDefinitionId = role, Scope = scope });

        var specs = new List<ResourceSpec>
        {
            In(new ResourceGroupSpec { Name = group }),
            In(new IdentitySpec { Name = identity }),
            In(new LogWorkspaceSpec { Name = workspace, DailyQuotaGb = c.LogWorkspace.DailyQuotaGb }),
            In(new StorageAccountSpec { Name = account }),
            In(new FileShareSpec { Name = BrainLogShare, StorageAccount = account, QuotaGb = c.StorageQuotaGb }),
            In(new BlobContainerSpec { Name = grainState, StorageAccount = account }),
            In(new BlobContainerSpec { Name = lease, StorageAccount = account }),
        };
        if (withCloud)
        {
            specs.Add(In(new FileShareSpec { Name = CloudBrainLogShare, StorageAccount = account, QuotaGb = c.StorageQuotaGb }));
            specs.Add(In(new BlobContainerSpec { Name = cloud.GrainState, StorageAccount = account }));
            specs.Add(In(new BlobContainerSpec { Name = cloud.Lease, StorageAccount = account }));
        }
        if (c.Registry.Enabled) { specs.Add(In(new RegistrySpec { Name = registry, Sku = c.Registry.Sku })); }
        specs.Add(In(new KeyVaultSpec { Name = vault }));
        if (c.InstallerPrincipalId.Length > 0)
        {
            specs.Add(In(new RoleGrantSpec { Name = $"{app}-installer-secrets", Principal = c.InstallerPrincipalId, RoleDefinitionId = KeyVaultSecretsOfficer, Scope = vaultScope }));
        }
        if (c.Postgres.Enabled) { specs.AddRange(PostgresSpecs(c, vault).Select(In)); }
        if (c.Foundry.Enabled) { specs.AddRange(FoundrySpecs(c).Select(In)); }
        if (c.CostGuardrails.Enabled) { specs.AddRange(CostGuardrailSpecs(c).Select(In)); }
        specs.Add(In(new ManagedEnvironmentSpec
        {
            Name = environment,
            LogWorkspace = workspace,
            Storages = withCloud
                ?
                [
                    new EnvironmentStorageSpec { Name = BrainLogShare, StorageAccount = account, ShareName = BrainLogShare },
                    new EnvironmentStorageSpec { Name = CloudBrainLogShare, StorageAccount = account, ShareName = CloudBrainLogShare },
                ]
                : [new EnvironmentStorageSpec { Name = BrainLogShare, StorageAccount = account, ShareName = BrainLogShare }],
        }));
        specs.Add(Grant("vault-secrets", KeyVaultSecretsUser, vaultScope));
        specs.Add(Grant("storage-blobs", StorageBlobDataContributor, accountScope));
        specs.Add(Grant("storage-tables", StorageTableDataContributor, accountScope));
        if (c.Registry.Enabled) { specs.Add(Grant("registry-pull", AcrPull, registryScope)); }
        if (c.Foundry.Enabled)
        {
            var foundryScope = $"{scopePrefix}/Microsoft.CognitiveServices/accounts/{c.FoundryName}";
            specs.Add(Grant("foundry-openai-user", CognitiveServicesOpenAIUser, foundryScope));
            specs.Add(Grant("foundry-cognitive-user", CognitiveServicesUser, foundryScope));
        }
        // Losing the master key loses the brain: a later install never overwrites it.
        specs.Add(In(new SecretSpec { Name = MasterKeySecret, Vault = vault, Overwrite = false }));
        if (!string.IsNullOrWhiteSpace(c.SandboxImage))
        {
            specs.Add(In(new SecretSpec { Name = SandboxEnrollKeySecret, Vault = vault, Overwrite = false }));
        }
        // The installer fills the value when the secrets file carries one; the token is then replaced.
        if (c.GhcrUsername.Length > 0) { specs.Add(In(new SecretSpec { Name = GhcrTokenSecret, Vault = vault, Overwrite = true })); }
        KeyVaultSecretRef[] osAndCloudSecrets = !string.IsNullOrWhiteSpace(c.SandboxImage)
            ?
            [
                new KeyVaultSecretRef { Name = MasterKeySecret, Vault = vault, VaultSecret = MasterKeySecret, Variable = IntoChatOSNames.MasterKeyEnvironmentVariable },
                new KeyVaultSecretRef { Name = SandboxEnrollKeySecret, Vault = vault, VaultSecret = SandboxEnrollKeySecret, Variable = "IntoChatOS__Modules__sandbox__Options__EnrollKey" },
                .. extraSecrets,
            ]
            : [new KeyVaultSecretRef { Name = MasterKeySecret, Vault = vault, VaultSecret = MasterKeySecret, Variable = IntoChatOSNames.MasterKeyEnvironmentVariable }, .. extraSecrets];
        var osDelta = c.AppFor(AppDeltaConfig.OsRole);
        specs.Add(In(new ContainerAppSpec
        {
            Name = app,
            Environment = environment,
            Identity = identity,
            Image = c.OsImage,
            Cpu = c.Cpu,
            Memory = c.Memory,
            IngressPort = HttpPort,
            RegistryServer = c.LoginServer,
            // Liveness is the process alone, readiness the drain, startup waits for dependencies.
            ProbePaths = [HostProbePaths.Alive, HostProbePaths.Ready, HostProbePaths.Health],
            // The OS silo refuses a second silo in its cluster (SingleSiloGuard): enforce single-replica scaling
            // (minReplicas: 1, maxReplicas: 1) and stop the running revision before an update so two revisions never overlap.
            MinReplicas = 1,
            MaxReplicas = 1,
            StopBeforeUpdate = true,
            Variables = WithDelta(Variables(c, account, vault, lease, grainState, extraVariables), osDelta, osAndCloudSecrets),
            Secrets = osAndCloudSecrets,
            Ingress = Ingress(osDelta),
            VolumeMounts =
            [
                new VolumeMountSpec
                {
                    Volume = BrainLogVolume,
                    EnvironmentStorage = BrainLogShare,
                    MountPath = BrainLogDirectory(c),
                    // nobrl is deliberately absent: lease ownership does not need it. actimeo is absent because Container Apps
                    // refuses it (ContainerAppVolumeMountOptionsNotSupported); cache=strict keeps attribute reads coherent.
                    MountOptions = string.Create(CultureInfo.InvariantCulture, $"dir_mode=0700,file_mode=0600,uid={AppUid},gid={AppGid},mfsymlinks,cache=strict,nosharesock"),
                },
            ],
            Registries = c.GhcrUsername.Length > 0
                ? [new RegistryCredentialSpec { Server = GhcrServer, Username = c.GhcrUsername, Vault = vault, PasswordSecret = GhcrTokenSecret }]
                : [],
        }));
        if (withCloud)
        {
            // Its own cluster and storage namespace (cluster id, service id, grain state, lease, Home): two clusters never share
            // grain rows, and the OS silo's SingleSiloGuard never sees the cloud silo. Like the OS app, it publishes no gateway.
            var cloudVariables = Variables(c, account, vault, cloud.Lease, cloud.GrainState, extraVariables);
            cloudVariables["Orleans__ClusterId"] = cloud.ClusterId;
            cloudVariables["Orleans__ServiceId"] = cloud.ServiceId;
            cloudVariables[Variable(IntoChatOSNames.HomeKey)] = cloud.Home;
            cloudVariables[OrleansOption(OrleansIntegrationNames.GrainStateContainer)] = cloud.GrainState;
            cloudVariables[Variable(IntoChatOSNames.BrainStorageOwnershipContainerUriConfigurationKey)] = $"https://{account}.blob.core.windows.net/" + cloud.Lease;
            var cloudDelta = c.AppFor(AppDeltaConfig.CloudRole);
            specs.Add(In(new ContainerAppSpec
            {
                Name = c.CloudName,
                Environment = environment,
                Identity = identity,
                Image = c.CloudImage,
                Cpu = c.CloudCpu,
                Memory = c.CloudMemory,
                IngressPort = HttpPort,
                RegistryServer = c.LoginServer,
                ProbePaths = [HostProbePaths.Alive, HostProbePaths.Ready, HostProbePaths.Health],
                // Single-silo cluster: enforce single-replica scaling (minReplicas: 1, maxReplicas: 1) and stop before update.
                MinReplicas = 1,
                MaxReplicas = 1,
                StopBeforeUpdate = true,
                Variables = WithDelta(cloudVariables, cloudDelta, osAndCloudSecrets),
                Secrets = osAndCloudSecrets,
                Ingress = Ingress(cloudDelta),
                VolumeMounts =
                [
                    new VolumeMountSpec
                    {
                        Volume = BrainLogVolume,
                        EnvironmentStorage = CloudBrainLogShare,
                        MountPath = cloud.Home,
                        MountOptions = string.Create(CultureInfo.InvariantCulture, $"dir_mode=0700,file_mode=0600,uid={AppUid},gid={AppGid},mfsymlinks,cache=strict,nosharesock"),
                    },
                ],
                Registries = c.GhcrUsername.Length > 0
                    ? [new RegistryCredentialSpec { Server = GhcrServer, Username = c.GhcrUsername, Vault = vault, PasswordSecret = GhcrTokenSecret }]
                    : [],
            }));
        }
        if (!string.IsNullOrWhiteSpace(c.SandboxImage))
        {
            specs.Add(In(new ContainerAppSpec
            {
                Name = c.SandboxName,
                Environment = environment,
                Identity = identity,
                Image = c.SandboxImage,
                Cpu = c.SandboxCpu,
                Memory = c.SandboxMemory,
                MinReplicas = 0,
                MaxReplicas = 1,
                IngressPort = HttpPort,
                Ingress = new IngressSpec { External = false, TargetPort = HttpPort },
                RegistryServer = c.LoginServer,
                ProbePaths = [HostProbePaths.Alive, HostProbePaths.Ready, HostProbePaths.Health],
                Variables = new Dictionary<string, string>
                {
                    ["ASPNETCORE_ENVIRONMENT"] = "Production",
                    ["HOME"] = "/tmp",
                    ["SANDBOX_KERNEL_URL"] = $"http://{c.OsName}",
                },
                Secrets =
                [
                    new KeyVaultSecretRef { Name = SandboxEnrollKeySecret, Vault = vault, VaultSecret = SandboxEnrollKeySecret, Variable = "SANDBOX_ENROLL_KEY" },
                ],
                Registries = c.GhcrUsername.Length > 0
                    ? [new RegistryCredentialSpec { Server = GhcrServer, Username = c.GhcrUsername, Vault = vault, PasswordSecret = GhcrTokenSecret }]
                    : [],
            }));
        }
        if (c.DevSlotJob.Enabled)
        {
            var devSlotJobScope = $"{scopePrefix}/Microsoft.App/jobs/{c.DevSlotJobName}";
            // Dedicated least-privilege UAMI (AcrPull only): never shares the OS cluster UAMI's KeyVault/Storage/Foundry grants.
            specs.Add(In(new IdentitySpec { Name = c.DevSlotIdentityName }));
            if (c.Registry.Enabled)
            {
                specs.Add(In(new RoleGrantSpec
                {
                    Name = $"{c.DevSlotJobName}-registry-pull",
                    Principal = c.DevSlotIdentityName,
                    RoleDefinitionId = AcrPull,
                    Scope = registryScope,
                }));
            }
            // Least-privilege RBAC for the OS Container App UAMI strictly scoped to this single ACA Job resource
            // so AcaJobCandidateHost can start, poll, list, and stop executions.
            specs.Add(Grant("devslot-job-contributor", Contributor, devSlotJobScope));
            specs.Add(In(new ContainerAppsJobSpec
            {
                Name = c.DevSlotJobName,
                Environment = environment,
                Identity = c.DevSlotIdentityName,
                Image = c.DevSlotJob.Image,
                RegistryServer = c.LoginServer,
                Cpu = c.DevSlotJob.Cpu,
                Memory = c.DevSlotJob.Memory,
                Parallelism = c.DevSlotJob.Parallelism,
                ReplicaCompletionCount = 1,
                ReplicaTimeoutSeconds = c.DevSlotJob.ReplicaTimeoutSeconds,
                ReplicaRetryLimit = c.DevSlotJob.ReplicaRetryLimit,
                // Zero cluster secrets or custody keys injected; unprivileged UID 1000 /home/agent matches .devcontainer/Dockerfile.
                Variables = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["HOME"] = "/home/agent",
                    ["XDG_CONFIG_HOME"] = "/home/agent/.config",
                    ["XDG_DATA_HOME"] = "/home/agent/.local/share",
                    ["XDG_CACHE_HOME"] = "/home/agent/.cache",
                    ["TMPDIR"] = "/home/agent/tmp",
                    ["DOTNET_CLI_HOME"] = "/home/agent",
                    ["GIT_CONFIG_NOSYSTEM"] = "1",
                    ["GIT_CONFIG_GLOBAL"] = "/dev/null",
                    ["PLAYWRIGHT_BROWSERS_PATH"] = "/opt/playwright",
                    [Variable(IntoChatOSNames.HomeKey)] = "/home/agent/intochat-home",
                    [Variable(IntoChatOSNames.ConfiguredCustodyAcknowledgedConfigurationKey)] = "true",
                },
            }));
        }
        return [.. specs];
    }

    // The admin password is generated once (Overwrite false) unless the secrets file carries it. The canonical
    // IntegrationSchema secret (postgres-connectionstring) is rewritten on every install from the server host and password.
    private static IEnumerable<ResourceSpec> PostgresSpecs(InstallConfig c, string vault)
    {
        yield return new SecretSpec { Name = PostgresPasswordSecret, Vault = vault, Overwrite = false };
        yield return new PostgresSpec
        {
            Name = c.PostgresName,
            Sku = c.Postgres.Sku,
            Tier = c.Postgres.Tier,
            StorageGb = c.Postgres.StorageGb,
            AdminLogin = c.Postgres.AdminLogin,
            Vault = vault,
            AdminPasswordSecret = PostgresPasswordSecret,
        };
        foreach (var database in c.Postgres.Databases)
        {
            yield return new PostgresDatabaseSpec { Name = database, Server = c.PostgresName };
        }
        for (var i = 0; i < c.Postgres.Databases.Length; i++)
        {
            var database = c.Postgres.Databases[i];
            var connectionString = $"Host={PostgresHost(c)};Database={database};Username={c.Postgres.AdminLogin};Password={SecretSpec.Reference(PostgresPasswordSecret)}";
            yield return new SecretSpec
            {
                Name = i == 0 ? PostgresConnectionSecret : $"{PostgresConnectionSecret}-{database}",
                Vault = vault,
                Overwrite = true,
                Value = connectionString,
            };
        }
    }

    private static IEnumerable<ResourceSpec> FoundrySpecs(InstallConfig c)
    {
        yield return new FoundrySpec
        {
            Name = c.FoundryName,
            Sku = c.Foundry.Sku,
        };
        foreach (var deployment in c.Foundry.Deployments)
        {
            yield return new FoundryDeploymentSpec
            {
                Name = deployment.Name,
                Account = c.FoundryName,
                ModelName = deployment.ModelName,
                ModelFormat = deployment.ModelFormat,
                ModelVersion = deployment.ModelVersion,
                SkuName = deployment.SkuName,
                Capacity = deployment.Capacity,
            };
        }
    }

    private static IEnumerable<ResourceSpec> CostGuardrailSpecs(InstallConfig c)
    {
        var budgetEur = c.CostGuardrails.MonthlyBudgetEur;
        var budgetSuffix = Math.Abs(budgetEur - 185.0) < 0.001
            ? "hard-cap-185eur"
            : string.Create(CultureInfo.InvariantCulture, $"hard-cap-{(int)Math.Round(budgetEur)}eur");
        var budgetName = ResourceNames.For(c.Prefix, c.Env, budgetSuffix);
        if (budgetName.Length > 63)
        {
            budgetName = budgetName[..63].TrimEnd('-');
        }

        yield return new CostGuardrailSpec
        {
            Name = ResourceNames.For(c.Prefix, c.Env, "cost-policies"),
            ProtectedResourceGroups = c.CostGuardrails.ProtectedResourceGroups,
        };
        yield return new BudgetKillSwitchSpec
        {
            Name = ResourceNames.For(c.Prefix, c.Env, "cost-breaker"),
            MonthlyBudgetEur = budgetEur,
            AlertEmail = c.CostGuardrails.AlertEmail,
            ProtectedResourceGroups = c.CostGuardrails.ProtectedResourceGroups,
            AutomationAccountName = ResourceNames.For(c.Prefix, c.Env, "cost-aa"),
            RunbookName = "Stop-IntoChatCostBreaker",
            ActionGroupName = ResourceNames.For(c.Prefix, c.Env, "cost-ag"),
            BudgetName = budgetName,
        };
    }

    public static string DryRunLine(ResourceSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return $"ensure {spec.Kind} {spec.Name} in {spec.ResourceGroup}";
    }

    public static string Summary(IReadOnlyCollection<ResourceSpec> specs)
    {
        ArgumentNullException.ThrowIfNull(specs);
        var counts = specs.GroupBy(spec => spec.Kind).OrderBy(group => group.Key, StringComparer.Ordinal).Select(group => $"{group.Key}={group.Count()}");
        return $"summary: {specs.Count} resources in {string.Join(", ", specs.Select(spec => spec.ResourceGroup).Distinct())} ({string.Join(", ", counts)})";
    }

    // The app's env delta wins over everything the plan and the modules derived. A delta never shadows a secret variable,
    // which would bind one name twice.
    private static Dictionary<string, string> WithDelta(Dictionary<string, string> variables, AppDeltaConfig delta, KeyVaultSecretRef[] secrets)
    {
        foreach (var (name, value) in delta.Env)
        {
            if (secrets.Any(secret => string.Equals(secret.Variable, name, StringComparison.Ordinal)))
            {
                throw new InvalidOperationException($"The apps env delta '{name}' would replace a Key Vault secret variable.");
            }
            variables[name] = value;
        }
        return variables;
    }

    private static IngressSpec Ingress(AppDeltaConfig delta) => new()
    {
        CustomDomains = [.. delta.CustomDomains.Select(static domain => new CustomDomainSpec
        {
            Name = domain.Name,
            CertificateId = domain.CertificateId,
            BindingType = domain.BindingType,
        })],
    };

    private static Dictionary<string, string> Variables(InstallConfig c, string account, string vault, string lease, string grainState, IReadOnlyDictionary<string, string> extra)
    {
        var blobs = $"https://{account}.blob.core.windows.net/";
        var variables = new Dictionary<string, string>
        {
            ["ASPNETCORE_ENVIRONMENT"] = "Production",
            // A hosted deployment declares its topology: the hosted posture rules apply, not the local loopback rule (D-21).
            [Variable(IntoChatOSNames.TopologyKey)] = IntoChatOSNames.TopologyCloud,
            ["IntoChatOS__Auth__Posture"] = "Secured",
            ["IntoChatOS__ForwardedHeaders__ForwardLimit"] = "2",
            ["IntoChatOS__ForwardedHeaders__KnownNetworks__0"] = "10.0.0.0/8",
            ["IntoChatOS__ForwardedHeaders__KnownNetworks__1"] = "100.64.0.0/10",
            ["IntoChatOS__ForwardedHeaders__KnownNetworks__2"] = "172.16.0.0/12",
            ["IntoChatOS__ForwardedHeaders__KnownNetworks__3"] = "192.168.0.0/16",
            ["IntoChatOS__ForwardedHeaders__KnownNetworks__4"] = "127.0.0.0/8",
            ["IntoChatOS__Modules__artcraft__Enabled"] = "false",
            ["IntoChatOS__Modules__clickhouse__Enabled"] = "false",
            ["Logging__LogLevel__IntoChat.OS.Authority.Integrations.IntegrationSeeder"] = "Information",
            // DefaultAzureCredential picks the user-assigned identity by this client id (Orleans stores, lease, vault).
            ["AZURE_CLIENT_ID"] = ContainerAppSpec.IdentityClientIdToken,
            // The cloud topology's account (its blob URI: tables and queues derive from it, token auth with the identity) and vault (P2-D-22).
            [Variable(IntoChatOSNames.CloudStorageConfigurationKey)] = blobs,
            [Variable(IntoChatOSNames.CloudKeyVaultConfigurationKey)] = $"https://{vault}.vault.azure.net/",
            ["Orleans__ClusterId"] = c.ClusterId,
            ["Orleans__ServiceId"] = c.ServiceId,
            // The mounted share is the Home; the brain log lives in <Home>/state.
            [Variable(IntoChatOSNames.HomeKey)] = BrainLogDirectory(c),
            [Variable(IntoChatOSNames.ConfiguredCustodyAcknowledgedConfigurationKey)] = "true",
            // The grain state stays in this install's per-format container (the orleans module option).
            [OrleansOption(OrleansIntegrationNames.GrainStateContainer)] = grainState,
            [Variable(IntoChatOSNames.BrainStorageOwnershipKindConfigurationKey)] = IntoChatOSNames.BrainStorageOwnershipBlobLease,
            [Variable(IntoChatOSNames.BrainStorageOwnershipContainerUriConfigurationKey)] = blobs + lease,
        };
        if (c.SettingsFor("auth").Get("PublicBaseUrl") is { Length: > 0 } publicBaseUrl
            && Uri.TryCreate(publicBaseUrl, UriKind.Absolute, out var publicUri))
        {
            var publicOrigin = $"{publicUri.Scheme}://{publicUri.Authority}";
            variables["IntoChatOS__ForwardedHeaders__AllowedHosts__0"] = publicUri.Host;
            variables["IntoChatOS__ForwardedHeaders__AllowedHosts__1"] = c.OsName;
            variables["IntoChatOS__Connections__PublicOrigin"] = publicOrigin;
            variables[SandboxKernelCallbackUrlVariable] = publicOrigin;
        }
        if (!c.Postgres.Enabled)
        {
            variables["IntoChatOS__Modules__postgres__Enabled"] = "false";
        }
        if (c.Foundry.Enabled)
        {
            variables[FoundryEndpointVariable] = FoundryEndpoint(c);
        }
        if (!string.IsNullOrWhiteSpace(c.SandboxImage))
        {
            variables[SandboxUrlVariable] = $"http://{c.SandboxName}";
        }
        if (c.DevSlotJob.Enabled)
        {
            variables[CandidateHostModeVariable] = "AcaJob";
            variables[AcaJobSubscriptionIdVariable] = c.Subscription;
            variables[AcaJobResourceGroupVariable] = c.GroupName;
            variables[AcaJobNameVariable] = c.DevSlotJobName;
            variables[AcaJobCpuVariable] = c.DevSlotJob.Cpu.ToString(CultureInfo.InvariantCulture);
            variables[AcaJobMemoryVariable] = c.DevSlotJob.Memory;
            variables[AcaJobParallelismVariable] = c.DevSlotJob.Parallelism.ToString(CultureInfo.InvariantCulture);
            variables[AcaJobReplicaTimeoutSecondsVariable] = c.DevSlotJob.ReplicaTimeoutSeconds.ToString(CultureInfo.InvariantCulture);
        }
        foreach (var (name, value) in extra) { variables[name] = value; }
        return variables;
    }

    private static string BrainLogDirectory(InstallConfig c) => "/data/brain/" + c.StorageFormat;

    // The Cloud app's storage namespace. The OS app keeps the install's own names (no OS data moves); the cloud's records are moved
    // into these once (BrainRecordMove), before the Cloud app first starts on them.
    private sealed record CloudNames(string ClusterId, string ServiceId, string GrainState, string Lease, string Home);

    private static CloudNames CloudNamespace(InstallConfig c) => new(
        c.ClusterId + "-cloud",
        c.ServiceId + "-cloud",
        "grainstate-cloud-" + c.StorageFormat,
        "brainlease-cloud-" + c.StorageFormat,
        "/data/brain-cloud/" + c.StorageFormat);

    private static string Variable(string configurationKey) => ConfigurationKeyGrammar.EnvironmentName(configurationKey);

    private static string OrleansOption(string option)
        => Variable(DigitalBrain.Modules.Configuration.ModuleConfiguration.ModuleOptionsSection(OrleansIntegrationNames.Id) + ":" + option);
}
