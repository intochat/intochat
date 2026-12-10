using System.Collections.Immutable;
using System.Diagnostics;
using DigitalBrain.Deployment.Pulumi;
using IntoChat.OS.Deployment;
using Pulumi;
using Pulumi.Testing;

namespace IntoChat.OS.Deployment.Tests.Unit;

public sealed class IntoChatOsStackFacts
{
    private const string SubscriptionId = "11111111-2222-3333-4444-555555555555";

    private sealed class InMemoryAzureMocks : IMocks
    {
        public Task<(string? id, object state)> NewResourceAsync(MockResourceArgs args)
        {
            var outputs = ImmutableDictionary.CreateBuilder<string, object>();
            foreach (var pair in args.Inputs)
            {
                if (pair.Value is not null)
                {
                    outputs[pair.Key] = pair.Value;
                }
            }

            var name = args.Inputs.TryGetValue("name", out var explicitName) && explicitName is string s && s.Length > 0
                ? s
                : args.Inputs.TryGetValue("containerAppName", out var appName) && appName is string ca && ca.Length > 0
                    ? ca
                    : args.Inputs.TryGetValue("vaultName", out var vaultName) && vaultName is string kv && kv.Length > 0
                        ? kv
                        : args.Inputs.TryGetValue("accountName", out var accName) && accName is string st && st.Length > 0
                            ? st
                            : args.Inputs.TryGetValue("registryName", out var regName) && regName is string acr && acr.Length > 0
                                ? acr
                                : args.Inputs.TryGetValue("environmentName", out var envName) && envName is string cae && cae.Length > 0
                                    ? cae
                                    : args.Inputs.TryGetValue("resourceGroupName", out var rgName) && rgName is string rg && rg.Length > 0 && args.Type == "azure-native:resources:ResourceGroup"
                                        ? rg
                                        : args.Name ?? "mock-resource";

            outputs["name"] = name;

            if (args.Type == "azure-native:operationalinsights:Workspace")
            {
                outputs["customerId"] = "00000000-0000-0000-0000-000000000099";
            }
            else if (args.Type == "azure-native:managedidentity:UserAssignedIdentity")
            {
                outputs["principalId"] = "00000000-0000-0000-0000-000000000042";
                outputs["clientId"] = "00000000-0000-0000-0000-000000000043";
            }
            else if (args.Type == "azure-native:containerregistry:Registry")
            {
                outputs["loginServer"] = $"{name}.azurecr.io";
            }
            else if (args.Type == "azure-native:storage:StorageAccount")
            {
                outputs["primaryEndpoints"] = ImmutableDictionary<string, object>.Empty.Add("blob", $"https://{name}.blob.core.windows.net/");
            }
            else if (args.Type == "azure-native:keyvault:Vault")
            {
                outputs["properties"] = ImmutableDictionary<string, object>.Empty.Add("vaultUri", $"https://{name}.vault.azure.net/");
            }

            var id = args.Type == "azure-native:resources:ResourceGroup"
                ? $"/subscriptions/{SubscriptionId}/resourceGroups/{name}"
                : $"/subscriptions/{SubscriptionId}/resourceGroups/mock-rg/providers/{args.Type}/{name}";

            return Task.FromResult<(string? id, object state)>((id, outputs.ToImmutable()));
        }

        public Task<object> CallAsync(MockCallArgs args)
        {
            var token = args.Token ?? string.Empty;
            if (token.Contains("getClientConfig", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult<object>(ImmutableDictionary<string, object>.Empty
                    .Add("clientId", "00000000-0000-0000-0000-000000000010")
                    .Add("objectId", "00000000-0000-0000-0000-000000000011")
                    .Add("subscriptionId", SubscriptionId)
                    .Add("tenantId", "00000000-0000-0000-0000-000000000012"));
            }

            if (token.Contains("getWorkspaceSharedKeys", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult<object>(ImmutableDictionary<string, object>.Empty
                    .Add("primarySharedKey", "mock-log-shared-key"));
            }

            if (token.Contains("listStorageAccountKeys", StringComparison.OrdinalIgnoreCase))
            {
                var keyEntry = ImmutableDictionary<string, object>.Empty
                    .Add("keyName", "key1")
                    .Add("value", "mock-storage-primary-key")
                    .Add("permissions", "FULL");
                return Task.FromResult<object>(ImmutableDictionary<string, object>.Empty
                    .Add("keys", ImmutableArray.Create<object>(keyEntry)));
            }

            return Task.FromResult<object>(ImmutableDictionary<string, object>.Empty);
        }
    }

    private sealed class TestOsStack : Stack
    {
        public IntoChatOsStackResources Deployed { get; }

        public TestOsStack()
        {
            var options = IntoChatOsStackOptions.FromVariables(
                environment: "test",
                variables: new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["AZURE_SUBSCRIPTION_ID"] = SubscriptionId,
                    ["AZURE_LOCATION"] = "polandcentral",
                    ["DEPLOYMENT_PREFIX"] = "selfhost",
                    ["ENABLED_INTEGRATIONS"] = "github,openai",
                    ["IntoChatOS:Integrations:github:AppId"] = "123456",
                    ["KV_MASTER_KEY"] = "test-master-key-value",
                    ["KV_SANDBOX_ENROLL_KEY"] = "test-sandbox-enroll-key",
                    ["KV_DEVBOX_AGENT_TOKEN"] = "test-devbox-agent-token",
                    ["KV_GITHUB_PRIVATE_KEY_PEM"] = "fake-pem",
                    ["KV_OPENAI_API_KEY"] = "sk-test-openai",
                    ["COST_MONTHLY_BUDGET"] = "150",
                    ["COST_ALERT_EMAILS"] = "ops@example.com",
                });

            var (resources, outputs) = IntoChatOsStack.Deploy(options);
            Deployed = resources;
            RegisterOutputs(outputs);
        }
    }

    [Fact]
    public async Task DeploySynthesizesCompleteSelfHostableStackInMemoryWithoutLiveAzureMutations()
    {
        var resources = await global::Pulumi.Deployment.TestAsync<TestOsStack>(
            new InMemoryAzureMocks(),
            new TestOptions { IsPreview = true });

        var stack = Assert.Single(resources.OfType<TestOsStack>());
        var deployed = stack.Deployed;

        // Deterministic {prefix}+hash naming
        Assert.Equal("selfhost", deployed.Naming.Prefix);
        Assert.Equal("test", deployed.Naming.Environment);
        Assert.Contains(deployed.Naming.SubscriptionScopeHash, deployed.Naming.KeyVaultName, StringComparison.Ordinal);
        Assert.Contains(deployed.Naming.SubscriptionScopeHash, deployed.Naming.StorageAccountName, StringComparison.Ordinal);

        // Core compute apps: os, sandbox, and scale-to-zero devbox
        var containerApps = resources.OfType<global::Pulumi.AzureNative.App.ContainerApp>().ToArray();
        Assert.Equal(3, containerApps.Length);
        Assert.NotNull(deployed.OsApp);
        Assert.NotNull(deployed.SandboxApp);
        Assert.NotNull(deployed.DevBoxApp);

        // Every ContainerApp env[].secretRef is declared in configuration.secrets[]
        foreach (var app in containerApps)
        {
            var config = await ResolveAsync(app.Configuration);
            var template = await ResolveAsync(app.Template);
            Assert.NotNull(config);
            Assert.NotNull(template);

            var declaredSecrets = config!.Secrets
                .Select(s => s.Name)
                .Where(n => !string.IsNullOrEmpty(n))
                .ToHashSet(StringComparer.Ordinal);

            var referencedSecrets = template!.Containers
                .SelectMany(c => c.Env)
                .Select(e => e.SecretRef)
                .Where(r => !string.IsNullOrEmpty(r))
                .ToArray();

            Assert.All(referencedSecrets, secretRef => Assert.Contains(secretRef!, declaredSecrets));
        }

        // DevBox scales to zero (minReplicas: 0), allocates 2.0 vCPU / 4Gi, exposes internal ingress on 8080, and mounts /workspaces
        var devBoxConfig = await ResolveAsync(deployed.DevBoxApp!.Configuration);
        Assert.NotNull(devBoxConfig);
        Assert.NotNull(devBoxConfig!.Ingress);
        Assert.False(devBoxConfig.Ingress!.External);
        Assert.Equal(8080, devBoxConfig.Ingress.TargetPort);
        Assert.Contains(devBoxConfig.Secrets, s => s.Name == IntoChatOsIntegrations.DevBoxAgentTokenSecretName);
        Assert.DoesNotContain(devBoxConfig.Secrets, s => s.Name == IntoChatOsIntegrations.MasterKeySecretName);
        Assert.DoesNotContain(devBoxConfig.Secrets, s => s.Name == "github-private-key-pem");

        var devBoxTemplate = await ResolveAsync(deployed.DevBoxApp!.Template);
        Assert.NotNull(devBoxTemplate);
        Assert.Equal(0, devBoxTemplate!.Scale?.MinReplicas);
        Assert.Equal(1, devBoxTemplate.Scale?.MaxReplicas);
        var devBoxContainer = Assert.Single(devBoxTemplate.Containers);
        Assert.Equal(2.0, devBoxContainer.Resources?.Cpu);
        Assert.Equal("4Gi", devBoxContainer.Resources?.Memory);
        Assert.Contains(devBoxContainer.Env, e => e.Name == "INTOCHAT_DEVBOX_WORKSPACES_ROOT" && e.Value == IntoChatOsStack.WorkspacesMountPath);
        Assert.Contains(devBoxContainer.Env, e => e.Name == IntoChatOsIntegrations.DevBoxAgentTokenEnvVarName && e.SecretRef == IntoChatOsIntegrations.DevBoxAgentTokenSecretName);
        var devBoxMount = Assert.Single(devBoxContainer.VolumeMounts);
        Assert.Equal(IntoChatOsStack.WorkspacesMountPath, devBoxMount.MountPath);
        var devBoxVolume = Assert.Single(devBoxTemplate.Volumes);
        Assert.Equal("workspaces", devBoxVolume.StorageName);

        // OS receives DevBox URL, workspaces root, and INTOCHAT_DEVBOX_AGENT_TOKEN secret ref
        var osTemplate = await ResolveAsync(deployed.OsApp.Template);
        Assert.NotNull(osTemplate);
        var osContainer = Assert.Single(osTemplate!.Containers);
        Assert.Contains(osContainer.Env, e => e.Name == "INTOCHAT_DEVBOX_AGENT_URL" && e.Value == $"http://{deployed.Naming.ContainerAppName("devbox")}");
        Assert.Contains(osContainer.Env, e => e.Name == "INTOCHAT_DEVBOX_WORKSPACES_ROOT" && e.Value == IntoChatOsStack.WorkspacesMountPath);
        Assert.Contains(osContainer.Env, e => e.Name == IntoChatOsIntegrations.OsDevBoxAgentTokenEnvVarName && e.SecretRef == IntoChatOsIntegrations.DevBoxAgentTokenSecretName);

        // COST_MONTHLY_BUDGET dollars become the deployment-wide compute cap in micro-credits.
        Assert.Contains(
            osContainer.Env,
            e => e.Name == "IntoChatOS__Modules__flutter__Options__Compute__MonthlyBudgetMicros" && e.Value == "150000000");

        // Sandbox never receives AppOnly secrets (master-key, github-private-key-pem)
        var sandboxConfig = await ResolveAsync(deployed.SandboxApp!.Configuration);
        Assert.NotNull(sandboxConfig);
        Assert.Contains(sandboxConfig!.Secrets, s => s.Name == IntoChatOsIntegrations.SandboxEnrollKeySecretName);
        Assert.DoesNotContain(sandboxConfig.Secrets, s => s.Name == IntoChatOsIntegrations.MasterKeySecretName);
        Assert.DoesNotContain(sandboxConfig.Secrets, s => s.Name == "github-private-key-pem");

        // Role assignments: devbox and sandbox receive KeyVaultSecretsUser only when they have secrets
        var roleAssignments = resources.OfType<global::Pulumi.AzureNative.Authorization.RoleAssignment>().ToArray();
        Assert.Contains(roleAssignments, r => r.GetResourceName() == "role-devbox-kv-secrets");
        Assert.Contains(roleAssignments, r => r.GetResourceName() == "role-sandbox-kv-secrets");

        // Cost guardrails: RG-scoped Consumption Budget + PolicyDefinition/PolicyAssignment
        Assert.NotNull(deployed.CostGuardrails);
        Assert.NotNull(deployed.CostGuardrails!.Budget);
        Assert.NotNull(deployed.CostGuardrails.ContainerAppsPolicyAssignment);
        var budgetAmount = await ResolveAsync(deployed.CostGuardrails.Budget!.Amount);
        var policyScope = await ResolveAsync(deployed.CostGuardrails.ContainerAppsPolicyAssignment!.Scope);
        Assert.Equal(150.0, budgetAmount);
        Assert.StartsWith($"/subscriptions/{SubscriptionId}/resourceGroups/", policyScope, StringComparison.Ordinal);
    }

    [Fact]
    public void PreflightValidatorCompletesUnderThreeSecondsAndEnforcesRequiredSecretsWithActionableHints()
    {
        var sw = Stopwatch.StartNew();

        var missingOptions = IntoChatOsIntegrations.BuildPreflightOptions(
            environment: "test",
            enabledIntegrations: ["github", "openai"],
            variables: new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                ["AZURE_SUBSCRIPTION_ID"] = SubscriptionId,
                ["AZURE_LOCATION"] = "polandcentral",
            },
            gitHubRepository: "acme/intochat-os");

        var failResult = DeploymentPreflightValidator.Validate(missingOptions);
        Assert.False(failResult.IsValid);
        var report = failResult.MarkdownReport;
        Assert.Contains("KV_MASTER_KEY", report, StringComparison.Ordinal);
        Assert.Contains("KV_SANDBOX_ENROLL_KEY", report, StringComparison.Ordinal);
        Assert.Contains("KV_GITHUB_PRIVATE_KEY_PEM", report, StringComparison.Ordinal);
        Assert.Contains("KV_OPENAI_API_KEY", report, StringComparison.Ordinal);
        Assert.Contains("gh secret set", report, StringComparison.Ordinal);

        var completeOptions = IntoChatOsIntegrations.BuildPreflightOptions(
            environment: "test",
            enabledIntegrations: ["github", "openai"],
            variables: new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                ["AZURE_SUBSCRIPTION_ID"] = SubscriptionId,
                ["AZURE_LOCATION"] = "polandcentral",
                ["IntoChatOS:Integrations:github:AppId"] = "42",
                ["KV_MASTER_KEY"] = "mk",
                ["KV_SANDBOX_ENROLL_KEY"] = "sek",
                ["KV_GITHUB_PRIVATE_KEY_PEM"] = "pem",
                ["KV_OPENAI_API_KEY"] = "sk-123",
            });

        var passResult = DeploymentPreflightValidator.Validate(completeOptions);
        sw.Stop();

        Assert.True(passResult.IsValid, passResult.MarkdownReport);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3), $"Preflight validation took {sw.Elapsed.TotalMilliseconds:F0}ms (budget <3000ms).");
    }

    [Theory]
    [InlineData("150", 150_000_000L)]
    [InlineData("0.5", 500_000L)]
    [InlineData("0", null)]
    [InlineData(null, null)]
    public void CostMonthlyBudgetBecomesAComputeBudgetInMicros(string? monthlyBudget, long? expected)
    {
        var variables = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["AZURE_SUBSCRIPTION_ID"] = SubscriptionId,
            ["AZURE_LOCATION"] = "polandcentral",
        };
        if (monthlyBudget is not null)
        {
            variables["COST_MONTHLY_BUDGET"] = monthlyBudget;
        }

        var options = IntoChatOsStackOptions.FromVariables("test", variables);
        Assert.Equal(expected, options.ComputeMonthlyBudgetMicros);
    }

    [Fact]
    public async Task ZeroCostBudgetEmitsNoComputeOptionSoTheModuleDefaultApplies()
    {
        var resources = await global::Pulumi.Deployment.TestAsync<ZeroBudgetStack>(
            new InMemoryAzureMocks(),
            new TestOptions { IsPreview = true });

        var osApp = Assert.Single(resources.OfType<global::Pulumi.AzureNative.App.ContainerApp>());
        var template = await ResolveAsync(osApp.Template);
        Assert.NotNull(template);
        var container = Assert.Single(template!.Containers);
        Assert.DoesNotContain(container.Env, e => e.Name == "IntoChatOS__Modules__flutter__Options__Compute__MonthlyBudgetMicros");
    }

    private sealed class ZeroBudgetStack : Stack
    {
        public ZeroBudgetStack()
        {
            var options = IntoChatOsStackOptions.FromVariables(
                environment: "test",
                variables: new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["AZURE_SUBSCRIPTION_ID"] = SubscriptionId,
                    ["AZURE_LOCATION"] = "polandcentral",
                    ["KV_MASTER_KEY"] = "test-master-key-value",
                    ["COST_MONTHLY_BUDGET"] = "0",
                    ["INTOCHAT_INCLUDE_SANDBOX"] = "false",
                    ["INTOCHAT_INCLUDE_DEVBOX"] = "false",
                });

            var (_, outputs) = IntoChatOsStack.Deploy(options);
            RegisterOutputs(outputs);
        }
    }

    [Fact]
    public async Task DeployOmitsKeyVaultSecretRoleForDevBoxAndSandboxWhenTheirSecretsAreAbsent()
    {
        var resources = await global::Pulumi.Deployment.TestAsync<NoDevBoxOrSandboxSecretStack>(
            new InMemoryAzureMocks(),
            new TestOptions { IsPreview = true });

        var roleAssignments = resources.OfType<global::Pulumi.AzureNative.Authorization.RoleAssignment>().ToArray();
        Assert.Contains(roleAssignments, r => r.GetResourceName() == "role-os-kv-secrets");
        Assert.DoesNotContain(roleAssignments, r => r.GetResourceName() == "role-devbox-kv-secrets");
        Assert.DoesNotContain(roleAssignments, r => r.GetResourceName() == "role-sandbox-kv-secrets");
    }

    private sealed class NoDevBoxOrSandboxSecretStack : Stack
    {
        public NoDevBoxOrSandboxSecretStack()
        {
            var options = IntoChatOsStackOptions.FromVariables(
                environment: "test",
                variables: new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["AZURE_SUBSCRIPTION_ID"] = SubscriptionId,
                    ["AZURE_LOCATION"] = "polandcentral",
                    ["KV_MASTER_KEY"] = "test-master-key-value",
                });

            var (_, outputs) = IntoChatOsStack.Deploy(options);
            RegisterOutputs(outputs);
        }
    }

    private static Task<T> ResolveAsync<T>(Output<T> output)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        output.Apply(value =>
        {
            tcs.TrySetResult(value);
            return value;
        });
        return tcs.Task;
    }
}
