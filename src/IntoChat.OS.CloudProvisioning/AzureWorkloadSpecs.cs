namespace IntoChat.OS.Modules.Microsoft.Azure;

public sealed record EnvironmentStorageSpec
{
    public string Name { get; init; } = "";
    public string StorageAccount { get; init; } = "";
    public string ShareName { get; init; } = "";
}

public sealed record ManagedEnvironmentSpec : ResourceSpec
{
    public string LogWorkspace { get; init; } = "";
    public string? SubnetId { get; init; }
    public EnvironmentStorageSpec[] Storages { get; init; } = [];

    public override string Kind => ResourceKinds.ManagedEnvironment;
}

public sealed record KeyVaultSecretRef
{
    public string Name { get; init; } = "";
    public string Vault { get; init; } = "";
    public string VaultSecret { get; init; } = "";
    public string Variable { get; init; } = "";
}

public sealed record VolumeMountSpec
{
    public string Volume { get; init; } = "";
    public string EnvironmentStorage { get; init; } = "";
    public string MountPath { get; init; } = "";
    public string MountOptions { get; init; } = "";
}

public sealed record IngressSpec
{
    public bool External { get; init; } = true;
    public int TargetPort { get; init; }
    public CustomDomainSpec[] CustomDomains { get; init; } = [];
}

public sealed record CustomDomainSpec
{
    public string Name { get; init; } = "";
    public string CertificateId { get; init; } = "";
    public string BindingType { get; init; } = "SniEnabled";
}

public sealed record SecretFileSpec
{
    public string Name { get; init; } = "";
    public string Vault { get; init; } = "";
    public string VaultSecret { get; init; } = "";
    public string Path { get; init; } = "";
}

public sealed record RegistryCredentialSpec
{
    public string Server { get; init; } = "";
    public string Identity { get; init; } = "";
    public string Username { get; init; } = "";
    public string Vault { get; init; } = "";
    public string PasswordSecret { get; init; } = "";
}

public sealed record ContainerAppSpec : ResourceSpec
{
    public const string IdentityClientIdToken = "{identity-client-id}";

    public string Environment { get; init; } = "";
    public string Image { get; init; } = "";
    public double Cpu { get; init; } = 0.5;
    public string Memory { get; init; } = "1Gi";
    public int MinReplicas { get; init; } = 1;
    public int MaxReplicas { get; init; } = 1;
    public Dictionary<string, string> Variables { get; init; } = [];
    public KeyVaultSecretRef[] Secrets { get; init; } = [];
    public string Identity { get; init; } = "";
    public int IngressPort { get; init; } = 8080;
    public int[] InternalPorts { get; init; } = [];
    public VolumeMountSpec[] VolumeMounts { get; init; } = [];
    public string RegistryServer { get; init; } = "";
    public string[] ProbePaths { get; init; } = [];
    public int TerminationGracePeriodSeconds { get; init; } = 60;
    public IngressSpec Ingress { get; init; } = new();
    public SecretFileSpec[] SecretFiles { get; init; } = [];
    public RegistryCredentialSpec[] Registries { get; init; } = [];
    public bool StopBeforeUpdate { get; init; }

    public override string Kind => ResourceKinds.ContainerApp;
}

public sealed record ContainerAppsJobSpec : ResourceSpec
{
    public string Environment { get; init; } = "";
    public string Identity { get; init; } = "";
    public string Image { get; init; } = "";
    public string RegistryServer { get; init; } = "";
    public double Cpu { get; init; } = 2.0;
    public string Memory { get; init; } = "4Gi";
    public int Parallelism { get; init; } = 1;
    public int ReplicaCompletionCount { get; init; } = 1;
    public int ReplicaTimeoutSeconds { get; init; } = 900;
    public int ReplicaRetryLimit { get; init; }
    public Dictionary<string, string> Variables { get; init; } = [];
    public RegistryCredentialSpec[] Registries { get; init; } = [];

    public override string Kind => ResourceKinds.ContainerAppsJob;
}

public sealed record RoleGrantSpec : ResourceSpec
{
    public string Principal { get; init; } = "";
    public string RoleDefinitionId { get; init; } = "";
    public string Scope { get; init; } = "";

    public override string Kind => ResourceKinds.RoleGrant;
}

public sealed record SecurityRuleSpec
{
    public string Name { get; init; } = "";
    public int Priority { get; init; }
    public string Direction { get; init; } = "Outbound";
    public string Access { get; init; } = "Allow";
    public string Protocol { get; init; } = "Tcp";
    public string DestinationAddressPrefix { get; init; } = "*";
    public string DestinationPortRange { get; init; } = "*";
}

public sealed record NetworkSecurityGroupSpec : ResourceSpec
{
    public SecurityRuleSpec[] Rules { get; init; } = [];

    public override string Kind => ResourceKinds.NetworkSecurityGroup;
}

public sealed record VirtualNetworkSpec : ResourceSpec
{
    public string AddressSpace { get; init; } = "10.0.0.0/16";

    public override string Kind => ResourceKinds.VirtualNetwork;
}

public sealed record SubnetSpec : ResourceSpec
{
    public string VirtualNetwork { get; init; } = "";
    public string AddressPrefix { get; init; } = "";
    public string NetworkSecurityGroup { get; init; } = "";
    public string DelegationService { get; init; } = "";

    public override string Kind => ResourceKinds.Subnet;
}

public sealed record RegistrySpec : ResourceSpec
{
    public string Sku { get; init; } = "Basic";

    public override string Kind => ResourceKinds.Registry;
}

public sealed record PostgresSpec : ResourceSpec
{
    public string Sku { get; init; } = "Standard_B1ms";
    public string Tier { get; init; } = "Burstable";
    public int StorageGb { get; init; } = 32;
    public string Version { get; init; } = "16";
    public string AdminLogin { get; init; } = "";
    public string Vault { get; init; } = "";
    public string AdminPasswordSecret { get; init; } = "";

    public override string Kind => ResourceKinds.Postgres;
}

public sealed record PostgresDatabaseSpec : ResourceSpec
{
    public string Server { get; init; } = "";

    public override string Kind => ResourceKinds.PostgresDatabase;
}

public sealed record FoundrySpec : ResourceSpec
{
    public string Sku { get; init; } = "S0";

    public override string Kind => ResourceKinds.Foundry;
}

public sealed record FoundryDeploymentSpec : ResourceSpec
{
    public string Account { get; init; } = "";
    public string ModelName { get; init; } = "";
    public string ModelFormat { get; init; } = "OpenAI";
    public string ModelVersion { get; init; } = "";
    public string SkuName { get; init; } = "GlobalStandard";
    public int Capacity { get; init; } = 10;

    public override string Kind => ResourceKinds.FoundryDeployment;
}

public sealed record CostGuardrailSpec : ResourceSpec
{
    public string[] ProtectedResourceGroups { get; init; } = ["LeedGenerator", "sv", "NetworkWatcherRG"];

    public override string Kind => ResourceKinds.CostGuardrail;
}

public sealed record BudgetKillSwitchSpec : ResourceSpec
{
    public double MonthlyBudgetEur { get; init; } = 185.0;
    public string AlertEmail { get; init; } = "vlad@intochat.io";
    public string[] ProtectedResourceGroups { get; init; } = ["LeedGenerator", "sv", "NetworkWatcherRG"];
    public string AutomationAccountName { get; init; } = "";
    public string RunbookName { get; init; } = "Stop-IntoChatCostBreaker";
    public string ActionGroupName { get; init; } = "";
    public string BudgetName { get; init; } = "intochat-hard-cap-185eur";

    public override string Kind => ResourceKinds.BudgetKillSwitch;
}
