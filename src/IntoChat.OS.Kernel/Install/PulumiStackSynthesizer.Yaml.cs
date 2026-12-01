using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain.Modules.Configuration;
using IntoChat.OS.Host.ServiceDefaults;
using IntoChat.OS.Kernel.AspireServer;
using IntoChat.OS.Modules.Microsoft.Azure;
using Orleans.Configuration;

namespace IntoChat.OS.Kernel.Install;

public static partial class PulumiStackSynthesizer
{
    private static string RenderStackConfigYaml(InstallConfig c)
    {
        return PulumiAssets.StackConfigYamlTemplate
            .Replace("{{subscription}}", c.Subscription, StringComparison.Ordinal)
            .Replace("{{location}}", c.Location, StringComparison.Ordinal)
            .Replace("{{env}}", c.Env, StringComparison.Ordinal)
            .Replace("{{groupName}}", c.GroupName, StringComparison.Ordinal)
            .Replace("{{osImage}}", c.OsImage, StringComparison.Ordinal);
    }

    private static string RenderPulumiYaml(
        InstallConfig c,
        DateTimeOffset now,
        IReadOnlyList<ResourceSpec> foundationSpecs,
        IReadOnlyList<SecretSpec> moduleSecretSpecs,
        ContainerAppSpec osApp,
        ContainerAppSpec? cloudApp = null,
        ContainerAppSpec? sandboxApp = null,
        ContainerAppsJobSpec? devSlotJob = null)
    {
        var rgLogical = LogicalResourceName(new ResourceGroupSpec { Name = c.GroupName });
        var logLogical = LogicalResourceName(new LogWorkspaceSpec { Name = c.LogsName });
        var stLogical = LogicalResourceName(new StorageAccountSpec { Name = c.StorageName });
        var envLogical = LogicalResourceName(new ManagedEnvironmentSpec { Name = c.EnvironmentName });
        var osLogical = LogicalResourceName(osApp);

        var resources = new StringBuilder();
        var allSecretSpecs = foundationSpecs.OfType<SecretSpec>()
            .Concat(moduleSecretSpecs)
            .Where(s => !s.External && !string.IsNullOrEmpty(s.Value))
            .ToArray();
        var secretValuesByName = allSecretSpecs.ToDictionary(s => s.Name, s => s.Value, StringComparer.Ordinal);

        var previousFoundryDeploymentByAccount = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var spec in foundationSpecs)
        {
            string? foundryDependencyLogical = null;
            if (spec is FoundryDeploymentSpec foundryDeployment)
            {
                foundryDependencyLogical = previousFoundryDeploymentByAccount.TryGetValue(foundryDeployment.Account, out var prevLogical)
                    ? prevLogical
                    : LogicalResourceName(new FoundrySpec { Name = foundryDeployment.Account });
                previousFoundryDeploymentByAccount[foundryDeployment.Account] = LogicalResourceName(foundryDeployment);
            }
            AppendResourceYaml(resources, c, now, spec, secretValuesByName, foundryDependencyLogical);
        }

        foreach (var secretSpec in moduleSecretSpecs.Where(s => !s.External && !string.IsNullOrEmpty(s.Value)))
        {
            AppendResourceYaml(resources, c, now, secretSpec, secretValuesByName);
        }

        var roleGrantSpecs = foundationSpecs.OfType<RoleGrantSpec>().ToArray();

        AppendContainerAppYaml(resources, c, osApp, allSecretSpecs, roleGrantSpecs);
        if (cloudApp is not null)
        {
            AppendContainerAppYaml(resources, c, cloudApp, allSecretSpecs, roleGrantSpecs);
        }
        if (sandboxApp is not null)
        {
            AppendContainerAppYaml(resources, c, sandboxApp, allSecretSpecs, roleGrantSpecs);
        }
        if (devSlotJob is not null)
        {
            AppendContainerAppsJobYaml(resources, c, devSlotJob, roleGrantSpecs);
        }

        var (osMinReplicas, osMaxReplicas) = ResolveScale(osApp);
        var resourcesYaml = resources.ToString().ReplaceLineEndings("\n").TrimEnd('\n');
        var rendered = PulumiAssets.PulumiYamlTemplate
            .Replace("{{env}}", c.Env, StringComparison.Ordinal)
            .Replace("{{rgLogical}}", rgLogical, StringComparison.Ordinal)
            .Replace("{{logLogical}}", logLogical, StringComparison.Ordinal)
            .Replace("{{storageLogical}}", stLogical, StringComparison.Ordinal)
            .Replace("{{groupName}}", c.GroupName, StringComparison.Ordinal)
            .Replace("{{vaultName}}", c.VaultName, StringComparison.Ordinal)
            .Replace("{{osAppName}}", osApp.Name, StringComparison.Ordinal)
            .Replace("{{osLogical}}", osLogical, StringComparison.Ordinal)
            .Replace("{{envLogical}}", envLogical, StringComparison.Ordinal)
            .Replace("{{osImage}}", osApp.Image, StringComparison.Ordinal)
            .Replace("\"{{osMinReplicas}}\"", osMinReplicas.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("\"{{osMaxReplicas}}\"", osMaxReplicas.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("\"{{moduleSecretsCount}}\"", osApp.Secrets.Length.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("\"{{moduleVariablesCount}}\"", osApp.Variables.Count.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        return PulumiAssets.ReplaceOptionalBlock(rendered, "  # {{resources}}", resourcesYaml);
    }

    private static string FoundationSection(string marker)
        => PulumiAssets.ExtractYamlSection(PulumiAssets.FoundationYamlTemplate, marker);

    private static void AppendResourceYaml(StringBuilder sb, InstallConfig c, DateTimeOffset now, ResourceSpec spec, IReadOnlyDictionary<string, string> secretValuesByName, string? foundryDependencyLogical = null)
    {
        var logical = LogicalResourceName(spec);
        var rgLogical = LogicalResourceName(new ResourceGroupSpec { Name = c.GroupName });
        var tagsBlock = BuildTagsYaml(AzureTags.Merge(spec), indent: 6);

        switch (spec)
        {
            case ResourceGroupSpec rg:
                sb.Append(PulumiAssets.ReplaceOptionalBlock(
                    FoundationSection("resource-group")
                        .Replace("\"{{logical}}\":", $"{logical}:", StringComparison.Ordinal)
                        .Replace("{{name}}", rg.Name, StringComparison.Ordinal)
                        .Replace("{{location}}", c.Location, StringComparison.Ordinal),
                    "      # {{tags}}",
                    tagsBlock));
                break;

            case IdentitySpec id:
                sb.Append(PulumiAssets.ReplaceOptionalBlock(
                    FoundationSection("identity")
                        .Replace("\"{{identityLogical}}\":", $"{logical}:", StringComparison.Ordinal)
                        .Replace("{{name}}", id.Name, StringComparison.Ordinal)
                        .Replace("{{rgLogical}}", rgLogical, StringComparison.Ordinal)
                        .Replace("{{location}}", c.Location, StringComparison.Ordinal),
                    "      # {{tags}}",
                    tagsBlock));
                break;

            case LogWorkspaceSpec log:
                var cappingBlock = log.DailyQuotaGb > 0
                    ? $"      workspaceCapping:\n        dailyQuotaGb: {log.DailyQuotaGb.ToString(CultureInfo.InvariantCulture)}"
                    : "";
                var logRendered = FoundationSection("log-workspace")
                    .Replace("\"{{logLogical}}\":", $"{logical}:", StringComparison.Ordinal)
                    .Replace("{{name}}", log.Name, StringComparison.Ordinal)
                    .Replace("{{rgLogical}}", rgLogical, StringComparison.Ordinal)
                    .Replace("{{location}}", c.Location, StringComparison.Ordinal)
                    .Replace("\"{{retentionDays}}\"", log.RetentionDays.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
                logRendered = PulumiAssets.ReplaceOptionalBlock(logRendered, "      # {{workspaceCapping}}", cappingBlock);
                sb.Append(PulumiAssets.ReplaceOptionalBlock(logRendered, "      # {{tags}}", tagsBlock));
                break;

            case StorageAccountSpec storage:
                sb.Append(PulumiAssets.ReplaceOptionalBlock(
                    FoundationSection("storage-account")
                        .Replace("\"{{storageLogical}}\":", $"{logical}:", StringComparison.Ordinal)
                        .Replace("{{name}}", storage.Name, StringComparison.Ordinal)
                        .Replace("{{rgLogical}}", rgLogical, StringComparison.Ordinal)
                        .Replace("{{location}}", c.Location, StringComparison.Ordinal)
                        .Replace("{{sku}}", storage.Sku, StringComparison.Ordinal),
                    "      # {{tags}}",
                    tagsBlock));
                break;

            case FileShareSpec share:
                sb.Append(FoundationSection("file-share")
                    .Replace("\"{{fileShareLogical}}\":", $"{logical}:", StringComparison.Ordinal)
                    .Replace("{{name}}", share.Name, StringComparison.Ordinal)
                    .Replace("{{accountLogical}}", LogicalResourceName(new StorageAccountSpec { Name = share.StorageAccount }), StringComparison.Ordinal)
                    .Replace("{{rgLogical}}", rgLogical, StringComparison.Ordinal)
                    .Replace("\"{{quotaGb}}\"", share.QuotaGb.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal));
                break;

            case BlobContainerSpec blob:
                sb.Append(FoundationSection("blob-container")
                    .Replace("\"{{blobContainerLogical}}\":", $"{logical}:", StringComparison.Ordinal)
                    .Replace("{{name}}", blob.Name, StringComparison.Ordinal)
                    .Replace("{{accountLogical}}", LogicalResourceName(new StorageAccountSpec { Name = blob.StorageAccount }), StringComparison.Ordinal)
                    .Replace("{{rgLogical}}", rgLogical, StringComparison.Ordinal));
                break;

            case RegistrySpec acr:
                sb.Append(PulumiAssets.ReplaceOptionalBlock(
                    FoundationSection("registry")
                        .Replace("\"{{registryLogical}}\":", $"{logical}:", StringComparison.Ordinal)
                        .Replace("{{name}}", acr.Name, StringComparison.Ordinal)
                        .Replace("{{rgLogical}}", rgLogical, StringComparison.Ordinal)
                        .Replace("{{location}}", c.Location, StringComparison.Ordinal)
                        .Replace("{{sku}}", acr.Sku, StringComparison.Ordinal),
                    "      # {{tags}}",
                    tagsBlock));
                break;

            case KeyVaultSpec kv:
                sb.Append(PulumiAssets.ReplaceOptionalBlock(
                    FoundationSection("key-vault")
                        .Replace("\"{{keyVaultLogical}}\":", $"{logical}:", StringComparison.Ordinal)
                        .Replace("{{name}}", kv.Name, StringComparison.Ordinal)
                        .Replace("{{rgLogical}}", rgLogical, StringComparison.Ordinal)
                        .Replace("{{location}}", c.Location, StringComparison.Ordinal)
                        .Replace("{{tenantId}}", string.IsNullOrEmpty(kv.TenantId) ? "${clientConfig.tenantId}" : kv.TenantId, StringComparison.Ordinal),
                    "      # {{tags}}",
                    tagsBlock));
                break;

            case PostgresSpec pg:
                var pgPassValue = secretValuesByName.GetValueOrDefault(pg.AdminPasswordSecret, "");
                sb.Append(PulumiAssets.ReplaceOptionalBlock(
                    FoundationSection("postgres")
                        .Replace("\"{{postgresLogical}}\":", $"{logical}:", StringComparison.Ordinal)
                        .Replace("\"{{postgresLogical}}-fw-azure\":", $"{logical}-fw-azure:", StringComparison.Ordinal)
                        .Replace("{{postgresLogical}}", logical, StringComparison.Ordinal)
                        .Replace("{{name}}", pg.Name, StringComparison.Ordinal)
                        .Replace("{{rgLogical}}", rgLogical, StringComparison.Ordinal)
                        .Replace("{{location}}", c.Location, StringComparison.Ordinal)
                        .Replace("{{adminLogin}}", pg.AdminLogin, StringComparison.Ordinal)
                        .Replace("\"{{adminPasswordQuoted}}\"", YamlQuote(pgPassValue), StringComparison.Ordinal)
                        .Replace("{{version}}", pg.Version, StringComparison.Ordinal)
                        .Replace("{{sku}}", pg.Sku, StringComparison.Ordinal)
                        .Replace("{{tier}}", pg.Tier, StringComparison.Ordinal)
                        .Replace("\"{{storageGb}}\"", pg.StorageGb.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal),
                    "      # {{tags}}",
                    tagsBlock));
                break;

            case PostgresDatabaseSpec pgDb:
                sb.Append(FoundationSection("postgres-database")
                    .Replace("\"{{postgresDbLogical}}\":", $"{logical}:", StringComparison.Ordinal)
                    .Replace("{{name}}", pgDb.Name, StringComparison.Ordinal)
                    .Replace("{{serverLogical}}", LogicalResourceName(new PostgresSpec { Name = pgDb.Server }), StringComparison.Ordinal)
                    .Replace("{{rgLogical}}", rgLogical, StringComparison.Ordinal));
                break;

            case FoundrySpec foundry:
                sb.Append(PulumiAssets.ReplaceOptionalBlock(
                    FoundationSection("foundry")
                        .Replace("\"{{foundryLogical}}\":", $"{logical}:", StringComparison.Ordinal)
                        .Replace("{{name}}", foundry.Name, StringComparison.Ordinal)
                        .Replace("{{rgLogical}}", rgLogical, StringComparison.Ordinal)
                        .Replace("{{location}}", c.Location, StringComparison.Ordinal)
                        .Replace("{{sku}}", foundry.Sku, StringComparison.Ordinal),
                    "      # {{tags}}",
                    tagsBlock));
                break;

            case FoundryDeploymentSpec deployment:
                var foundryLogical = LogicalResourceName(new FoundrySpec { Name = deployment.Account });
                var versionLine = !string.IsNullOrWhiteSpace(deployment.ModelVersion)
                    ? $"          version: \"{deployment.ModelVersion}\""
                    : "";
                sb.Append(PulumiAssets.ReplaceOptionalBlock(
                    FoundationSection("foundry-deployment")
                        .Replace("\"{{foundryDeploymentLogical}}\":", $"{logical}:", StringComparison.Ordinal)
                        .Replace("{{dependsOnLogical}}", foundryDependencyLogical ?? foundryLogical, StringComparison.Ordinal)
                        .Replace("{{name}}", deployment.Name, StringComparison.Ordinal)
                        .Replace("{{accountLogical}}", foundryLogical, StringComparison.Ordinal)
                        .Replace("{{rgLogical}}", rgLogical, StringComparison.Ordinal)
                        .Replace("{{skuName}}", deployment.SkuName, StringComparison.Ordinal)
                        .Replace("\"{{capacity}}\"", deployment.Capacity.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                        .Replace("{{modelFormat}}", deployment.ModelFormat, StringComparison.Ordinal)
                        .Replace("{{modelName}}", deployment.ModelName, StringComparison.Ordinal),
                    "          # {{modelVersion}}",
                    versionLine));
                break;

            case ManagedEnvironmentSpec env:
                sb.Append(PulumiAssets.ReplaceOptionalBlock(
                    FoundationSection("managed-environment")
                        .Replace("\"{{envLogical}}\":", $"{logical}:", StringComparison.Ordinal)
                        .Replace("{{name}}", env.Name, StringComparison.Ordinal)
                        .Replace("{{rgLogical}}", rgLogical, StringComparison.Ordinal)
                        .Replace("{{location}}", c.Location, StringComparison.Ordinal)
                        .Replace("{{logWorkspaceLogical}}", LogicalResourceName(new LogWorkspaceSpec { Name = env.LogWorkspace }), StringComparison.Ordinal),
                    "      # {{tags}}",
                    tagsBlock));
                foreach (var st in env.Storages)
                {
                    sb.Append(FoundationSection("managed-environment-storage")
                        .Replace("\"{{envStorageLogical}}\":", $"{logical}-storage-{st.Name}:", StringComparison.Ordinal)
                        .Replace("{{shareLogical}}", LogicalResourceName(new FileShareSpec { Name = st.ShareName }), StringComparison.Ordinal)
                        .Replace("{{envLogical}}", logical, StringComparison.Ordinal)
                        .Replace("{{rgLogical}}", rgLogical, StringComparison.Ordinal)
                        .Replace("{{storageName}}", st.Name, StringComparison.Ordinal)
                        .Replace("{{accountLogical}}", LogicalResourceName(new StorageAccountSpec { Name = st.StorageAccount }), StringComparison.Ordinal)
                        .Replace("{{shareName}}", st.ShareName, StringComparison.Ordinal));
                }
                break;

            case RoleGrantSpec grant:
                var idLogical = LogicalResourceName(new IdentitySpec { Name = grant.Principal });
                var isGuidPrincipal = Guid.TryParse(grant.Principal, out _);
                var principalExpr = isGuidPrincipal ? $"\"{grant.Principal}\"" : $"\"${{{idLogical}.principalId}}\"";
                var grantGuid = DeterministicGuid($"{grant.Scope}|{grant.Principal}|{grant.RoleDefinitionId}");
                var scopeDepLogical = grant.Scope switch
                {
                    var s when s.Contains("/Microsoft.KeyVault/vaults/", StringComparison.OrdinalIgnoreCase) => LogicalResourceName(new KeyVaultSpec { Name = c.VaultName }),
                    var s when s.Contains("/Microsoft.Storage/storageAccounts/", StringComparison.OrdinalIgnoreCase) => LogicalResourceName(new StorageAccountSpec { Name = c.StorageName }),
                    var s when s.Contains("/Microsoft.ContainerRegistry/registries/", StringComparison.OrdinalIgnoreCase) => LogicalResourceName(new RegistrySpec { Name = c.RegistryName }),
                    var s when s.Contains("/Microsoft.CognitiveServices/accounts/", StringComparison.OrdinalIgnoreCase) => LogicalResourceName(new FoundrySpec { Name = c.FoundryName }),
                    var s when s.Contains("/providers/Microsoft.App/jobs/", StringComparison.OrdinalIgnoreCase) => LogicalResourceName(new ContainerAppsJobSpec { Name = c.DevSlotJobName }),
                    _ => rgLogical,
                };
                sb.Append(PulumiAssets.ReplaceOptionalBlock(
                    FoundationSection("role-grant")
                        .Replace("\"{{roleGrantLogical}}\":", $"{logical}:", StringComparison.Ordinal)
                        .Replace("{{scopeDepLogical}}", scopeDepLogical, StringComparison.Ordinal)
                        .Replace("{{grantGuid}}", grantGuid, StringComparison.Ordinal)
                        .Replace("{{scope}}", grant.Scope, StringComparison.Ordinal)
                        .Replace("\"{{principalExpr}}\"", principalExpr, StringComparison.Ordinal)
                        .Replace("{{subscription}}", c.Subscription, StringComparison.Ordinal)
                        .Replace("{{roleDefinitionId}}", grant.RoleDefinitionId, StringComparison.Ordinal),
                    "      # {{principalType}}",
                    isGuidPrincipal ? "" : "      principalType: ServicePrincipal"));
                break;

            case SecretSpec secret when !secret.External && !string.IsNullOrEmpty(secret.Value):
                var installerOptions = c.InstallerPrincipalId.Length > 0
                    ? $"    options:\n      dependsOn: [\"${{{LogicalResourceName(new RoleGrantSpec { Name = $"{c.OsName}-installer-secrets" })}}}\"]"
                    : "";
                sb.Append(PulumiAssets.ReplaceOptionalBlock(
                    FoundationSection("key-vault-secret")
                        .Replace("\"{{secretLogical}}\":", $"{logical}:", StringComparison.Ordinal)
                        .Replace("{{name}}", secret.Name, StringComparison.Ordinal)
                        .Replace("{{vaultLogical}}", LogicalResourceName(new KeyVaultSpec { Name = secret.Vault }), StringComparison.Ordinal)
                        .Replace("{{rgLogical}}", rgLogical, StringComparison.Ordinal)
                        .Replace("\"{{valueQuoted}}\"", YamlQuote(secret.Value), StringComparison.Ordinal),
                    "    # {{options}}",
                    installerOptions));
                break;

            case CostGuardrailSpec guardrail:
                AppendCostGuardrailPoliciesYaml(sb, c, guardrail);
                break;

            case BudgetKillSwitchSpec killSwitch:
                AppendBudgetKillSwitchYaml(sb, c, now, killSwitch, rgLogical, AzureTags.Merge(spec));
                break;
        }
    }

    private static void AppendContainerAppYaml(
        StringBuilder output,
        InstallConfig c,
        ContainerAppSpec app,
        IReadOnlyList<SecretSpec> writtenSecrets,
        IReadOnlyList<RoleGrantSpec> roleGrants)
    {
        var logical = LogicalResourceName(app);
        var rgLogical = LogicalResourceName(new ResourceGroupSpec { Name = c.GroupName });
        var identityLogical = LogicalResourceName(new IdentitySpec { Name = app.Identity });
        var envLogical = LogicalResourceName(new ManagedEnvironmentSpec { Name = app.Environment });
        var identityResourceId = ResourceIds.For(c.Subscription, ResourceKinds.Identity, c.GroupName, app.Identity);
        var targetPort = app.Ingress.TargetPort > 0 ? app.Ingress.TargetPort : app.IngressPort;
        var (minReplicas, maxReplicas) = ResolveScale(app);
        var terminationGracePeriodSeconds = ResolveTerminationGracePeriodSeconds(app);

        var dependsOn = new List<string> { identityLogical, envLogical };
        dependsOn.AddRange(app.VolumeMounts.Select(m => $"{envLogical}-storage-{m.EnvironmentStorage}"));
        dependsOn.AddRange(roleGrants.Select(LogicalResourceName));
        dependsOn.AddRange(writtenSecrets.Select(LogicalResourceName));

        var trafficBlock = app.StopBeforeUpdate
            ? "          traffic:\n            - latestRevision: true\n              weight: 100"
            : "";
        var portMappingsBlock = BuildAdditionalPortMappingsYaml(app.InternalPorts);
        // Without domains of its own the stack leaves the live bindings alone; with them it owns the bindings, so an update
        // carries them instead of reverting to an older state.
        var ignoreChangesBlock = app.Ingress.CustomDomains.Length == 0
            ? "      ignoreChanges:\n        - configuration.ingress.customDomains"
            : "";
        var customDomainsBlock = BuildCustomDomainsYaml(app.Ingress.CustomDomains);
        var registriesBlock = app.RegistryServer.Length > 0
            ? $"        registries:\n          - server: \"{app.RegistryServer}\"\n            identity: \"{identityResourceId}\""
            : "";
        var secretsBlock = BuildContainerAppSecretsYaml(app.Secrets, identityResourceId);
        var probesBlock = BuildProbesYaml(app.ProbePaths, targetPort);
        var envBlock = BuildContainerAppEnvYaml(app, identityLogical);
        var (volumeMountsBlock, volumesBlock) = BuildVolumesYaml(app.VolumeMounts);
        var tagsBlock = BuildTagsYaml(AzureTags.Merge(app), indent: 6);

        var rendered = PulumiAssets.StripResourcesHeader(PulumiAssets.ContainerAppYamlTemplate)
            .Replace("\"{{logical}}\":", $"{logical}:", StringComparison.Ordinal)
            .Replace("{{appName}}", app.Name, StringComparison.Ordinal)
            .Replace("{{rgLogical}}", rgLogical, StringComparison.Ordinal)
            .Replace("{{location}}", c.Location, StringComparison.Ordinal)
            .Replace("{{envLogical}}", envLogical, StringComparison.Ordinal)
            .Replace("{{identityResourceId}}", identityResourceId, StringComparison.Ordinal)
            .Replace("\"{{activeRevisionsMode}}\"", app.StopBeforeUpdate ? "Multiple" : "Single", StringComparison.Ordinal)
            .Replace("\"{{ingressExternal}}\"", app.Ingress.External ? "true" : "false", StringComparison.Ordinal)
            .Replace("\"{{targetPort}}\"", targetPort.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("\"{{minReplicas}}\"", minReplicas.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("\"{{maxReplicas}}\"", maxReplicas.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("\"{{terminationGracePeriodSeconds}}\"", terminationGracePeriodSeconds.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{{image}}", app.Image, StringComparison.Ordinal)
            .Replace("\"{{cpu}}\"", app.Cpu.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{{memory}}", app.Memory, StringComparison.Ordinal);

        rendered = PulumiAssets.ReplaceOptionalBlock(rendered, "          # {{traffic}}", trafficBlock);
        rendered = PulumiAssets.ReplaceOptionalBlock(rendered, "      # {{ignoreChanges}}", ignoreChangesBlock);
        rendered = PulumiAssets.ReplaceOptionalBlock(rendered, "          # {{additionalPortMappings}}", portMappingsBlock);
        rendered = PulumiAssets.ReplaceOptionalBlock(rendered, "          # {{customDomains}}", customDomainsBlock);
        rendered = PulumiAssets.ReplaceOptionalBlock(rendered, "        # {{registries}}", registriesBlock);
        rendered = PulumiAssets.ReplaceOptionalBlock(rendered, "        # {{secrets}}", secretsBlock);
        rendered = PulumiAssets.ReplaceOptionalBlock(rendered, "            # {{probes}}", probesBlock);
        rendered = PulumiAssets.ReplaceOptionalBlock(rendered, "              # {{env}}", envBlock);
        rendered = PulumiAssets.ReplaceOptionalBlock(rendered, "            # {{volumeMounts}}", volumeMountsBlock);
        rendered = PulumiAssets.ReplaceOptionalBlock(rendered, "        # {{volumes}}", volumesBlock);
        rendered = PulumiAssets.ReplaceOptionalBlock(rendered, "      # {{tags}}", tagsBlock);

        var propsIndex = rendered.IndexOf("    properties:\n", StringComparison.Ordinal);
        var properties = rendered[propsIndex..];
        var trigger = app.StopBeforeUpdate ? TemplateTrigger(properties) : null;
        if (trigger is not null)
        {
            AppendStopBeforeUpdate(output, c, app, logical + "-stop", trigger);
            dependsOn.Add(logical + "-stop");
        }

        var dependsOnExpr = string.Join(", ", dependsOn.Distinct(StringComparer.Ordinal).Select(d => $"\"${{{d}}}\""));
        output.Append(rendered.Replace("[\"{{dependsOn}}\"]", $"[{dependsOnExpr}]", StringComparison.Ordinal));

        if (trigger is not null)
        {
            AppendStartAfterUpdate(output, c, app, logical + "-start", trigger, [logical, logical + "-stop"]);
        }
    }

    private static void AppendContainerAppsJobYaml(
        StringBuilder output,
        InstallConfig c,
        ContainerAppsJobSpec job,
        IReadOnlyList<RoleGrantSpec> roleGrants)
    {
        var logical = LogicalResourceName(job);
        var rgLogical = LogicalResourceName(new ResourceGroupSpec { Name = c.GroupName });
        var identityLogical = LogicalResourceName(new IdentitySpec { Name = job.Identity });
        var envLogical = LogicalResourceName(new ManagedEnvironmentSpec { Name = job.Environment });
        var identityResourceId = ResourceIds.For(c.Subscription, ResourceKinds.Identity, c.GroupName, job.Identity);
        var hasRegistryIdentity = job.RegistryServer.Length > 0 && job.Identity.Length > 0;

        var dependsOn = new List<string> { envLogical };
        if (hasRegistryIdentity)
        {
            dependsOn.Add(identityLogical);
            dependsOn.AddRange(roleGrants
                .Where(g => string.Equals(g.Principal, job.Identity, StringComparison.Ordinal)
                    && g.Scope.Contains("/Microsoft.ContainerRegistry/registries/", StringComparison.OrdinalIgnoreCase))
                .Select(LogicalResourceName));
        }

        var dependsOnExpr = string.Join(", ", dependsOn.Distinct(StringComparer.Ordinal).Select(d => $"\"${{{d}}}\""));
        var identityBlock = hasRegistryIdentity
            ? $"      identity:\n        type: UserAssigned\n        userAssignedIdentities:\n          - \"{identityResourceId}\""
            : "";
        var registriesBlock = hasRegistryIdentity
            ? $"        registries:\n          - server: \"{job.RegistryServer}\"\n            identity: \"{identityResourceId}\""
            : "";
        var envBlock = BuildSimpleEnvYaml(job.Variables);
        var tagsBlock = BuildTagsYaml(AzureTags.Merge(job), indent: 6);

        var rendered = PulumiAssets.StripResourcesHeader(PulumiAssets.DevSlotJobYamlTemplate)
            .Replace("\"{{logical}}\":", $"{logical}:", StringComparison.Ordinal)
            .Replace("[\"{{dependsOn}}\"]", $"[{dependsOnExpr}]", StringComparison.Ordinal)
            .Replace("{{jobName}}", job.Name, StringComparison.Ordinal)
            .Replace("{{rgLogical}}", rgLogical, StringComparison.Ordinal)
            .Replace("{{location}}", c.Location, StringComparison.Ordinal)
            .Replace("{{envLogical}}", envLogical, StringComparison.Ordinal)
            .Replace("\"{{replicaTimeout}}\"", job.ReplicaTimeoutSeconds.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("\"{{replicaRetryLimit}}\"", job.ReplicaRetryLimit.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("\"{{parallelism}}\"", job.Parallelism.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("\"{{replicaCompletionCount}}\"", job.ReplicaCompletionCount.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("\"{{imageQuoted}}\"", YamlQuote(job.Image), StringComparison.Ordinal)
            .Replace("\"{{cpu}}\"", job.Cpu.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{{memory}}", job.Memory, StringComparison.Ordinal);

        rendered = PulumiAssets.ReplaceOptionalBlock(rendered, "      # {{identity}}", identityBlock);
        rendered = PulumiAssets.ReplaceOptionalBlock(rendered, "        # {{registries}}", registriesBlock);
        rendered = PulumiAssets.ReplaceOptionalBlock(rendered, "            # {{env}}", envBlock);
        rendered = PulumiAssets.ReplaceOptionalBlock(rendered, "      # {{tags}}", tagsBlock);
        output.Append(rendered);
    }

    // Single-silo ContainerApps (StopBeforeUpdate = true) run Orleans with SingleSiloGuard:
    // enforce minReplicas: 1 and maxReplicas: 1 so Azure Container Apps never autoscales a conflicting replica.
    internal static (int MinReplicas, int MaxReplicas) ResolveScale(ContainerAppSpec app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.StopBeforeUpdate ? (1, 1) : (app.MinReplicas, app.MaxReplicas);
    }

    internal static readonly string DrainDelayVariable = ConfigurationKeyGrammar.EnvironmentName(HealthProbes.DrainDelayKey);

    // ACA must never send SIGKILL before the OS host finishes draining, stopping Kestrel, deactivating Orleans grains,
    // and writing Dead to cluster membership (ServerHostingExtensions.ShutdownTimeout).
    internal static int ResolveTerminationGracePeriodSeconds(ContainerAppSpec app)
    {
        ArgumentNullException.ThrowIfNull(app);
        TimeSpan? drainDelay = app.Variables.TryGetValue(DrainDelayVariable, out var rawDrain)
            && TimeSpan.TryParse(rawDrain, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
        var minimum = (int)Math.Ceiling(ServerHostingExtensions.ShutdownTimeout(drainDelay, GrainCollectionOptions.DEFAULT_DEACTIVATION_TIMEOUT).TotalSeconds);
        return Math.Max(app.TerminationGracePeriodSeconds, minimum);
    }

    // Only a template change makes a new revision, so only the template section (not the tags) triggers the stop and start.
    private static string TemplateTrigger(string properties)
    {
        var start = properties.IndexOf("      template:", StringComparison.Ordinal);
        var tags = properties.IndexOf("      tags:", start, StringComparison.Ordinal);
        var template = tags < 0 ? properties[start..] : properties[start..tags];
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(template.ReplaceLineEndings("\n"))));
    }

    private static void AppendStopBeforeUpdate(StringBuilder sb, InstallConfig c, ContainerAppSpec app, string logical, string trigger)
    {
        var waits = (ResolveTerminationGracePeriodSeconds(app) + 60) / 5;
        var rendered = PulumiAssets.StripResourcesHeader(PulumiAssets.CommandStopYamlTemplate)
            .Replace("\"{{logical}}\":", $"{logical}:", StringComparison.Ordinal)
            .Replace("{{trigger}}", trigger, StringComparison.Ordinal)
            .Replace("{{appName}}", app.Name, StringComparison.Ordinal)
            .Replace("{{groupName}}", c.GroupName, StringComparison.Ordinal)
            .Replace("{{waits}}", waits.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        rendered = PulumiAssets.ReplaceOptionalBlock(rendered, "        # {{azRetry}}", PulumiAssets.Indent(PulumiAssets.EscapePulumiYaml(PulumiAssets.AzRetryFunction), 8));
        rendered = PulumiAssets.ReplaceOptionalBlock(rendered, "        # {{stopBody}}", PulumiAssets.Indent(PulumiAssets.EscapePulumiYaml(PulumiAssets.StopRevisionsBody), 8));
        sb.Append(rendered);
        if (!rendered.EndsWith('\n'))
        {
            sb.Append('\n');
        }
    }

    private static void AppendStartAfterUpdate(StringBuilder sb, InstallConfig c, ContainerAppSpec app, string logical, string trigger, string[] after)
    {
        var dependsOn = string.Join(", ", after.Select(d => $"\"${{{d}}}\""));
        var rendered = PulumiAssets.StripResourcesHeader(PulumiAssets.CommandStartYamlTemplate)
            .Replace("\"{{logical}}\":", $"{logical}:", StringComparison.Ordinal)
            .Replace("[\"{{dependsOn}}\"]", $"[{dependsOn}]", StringComparison.Ordinal)
            .Replace("{{trigger}}", trigger, StringComparison.Ordinal)
            .Replace("{{appName}}", app.Name, StringComparison.Ordinal)
            .Replace("{{groupName}}", c.GroupName, StringComparison.Ordinal);
        rendered = PulumiAssets.ReplaceOptionalBlock(rendered, "        # {{azRetry}}", PulumiAssets.Indent(PulumiAssets.EscapePulumiYaml(PulumiAssets.AzRetryFunction), 8));
        rendered = PulumiAssets.ReplaceOptionalBlock(rendered, "        # {{startBody}}", PulumiAssets.Indent(PulumiAssets.EscapePulumiYaml(PulumiAssets.StartRevisionBody), 8));
        sb.Append(rendered);
        if (!rendered.EndsWith('\n'))
        {
            sb.Append('\n');
        }
    }

    private static string BuildAdditionalPortMappingsYaml(int[] ports)
    {
        if (ports.Length == 0)
        {
            return "";
        }
        var sb = new StringBuilder("          additionalPortMappings:\n");
        foreach (var port in ports)
        {
            sb.Append("            - external: false\n")
                .Append("              targetPort: ").Append(port).Append('\n')
                .Append("              exposedPort: ").Append(port).Append('\n');
        }
        return sb.ToString();
    }

    private static string BuildCustomDomainsYaml(CustomDomainSpec[] domains)
    {
        if (domains.Length == 0)
        {
            return "";
        }
        var sb = new StringBuilder("          customDomains:\n");
        foreach (var domain in domains)
        {
            sb.Append("            - name: ").Append(YamlQuote(domain.Name)).Append('\n')
                .Append("              bindingType: ").Append(YamlQuote(domain.BindingType)).Append('\n')
                .Append("              certificateId: ").Append(YamlQuote(domain.CertificateId)).Append('\n');
        }
        return sb.ToString();
    }

    private static string BuildContainerAppSecretsYaml(KeyVaultSecretRef[] secrets, string identityResourceId)
    {
        if (secrets.Length == 0)
        {
            return "";
        }
        var sb = new StringBuilder("        secrets:\n");
        foreach (var secret in secrets.DistinctBy(s => s.Name, StringComparer.Ordinal).OrderBy(s => s.Name, StringComparer.Ordinal))
        {
            sb.Append("          - name: \"").Append(secret.Name).Append("\"\n")
                .Append("            keyVaultUrl: \"https://").Append(secret.Vault).Append(".vault.azure.net/secrets/").Append(secret.VaultSecret).Append("\"\n")
                .Append("            identity: \"").Append(identityResourceId).Append("\"\n");
        }
        return sb.ToString();
    }

    private static string BuildProbesYaml(string[] probePaths, int targetPort)
    {
        if (probePaths.Length == 0)
        {
            return "";
        }
        ReadOnlySpan<string> probeTypes = ["Liveness", "Readiness", "Startup"];
        var sb = new StringBuilder("            probes:\n");
        for (var i = 0; i < probePaths.Length && i < probeTypes.Length; i++)
        {
            var probeType = probeTypes[i];
            var failureThreshold = string.Equals(probeType, "Startup", StringComparison.Ordinal) ? 30 : 3;
            sb.Append("              - type: ").Append(probeType).Append('\n')
                .Append("                httpGet:\n")
                .Append("                  path: ").Append(YamlQuote(probePaths[i])).Append('\n')
                .Append("                  port: ").Append(targetPort).Append('\n')
                .Append("                  scheme: HTTP\n")
                .Append("                periodSeconds: 10\n")
                .Append("                failureThreshold: ").Append(failureThreshold).Append('\n');
        }
        return sb.ToString();
    }

    private static string BuildContainerAppEnvYaml(ContainerAppSpec app, string identityLogical)
    {
        var sb = new StringBuilder();
        foreach (var (name, value) in app.Variables.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            // Values are literal. Pulumi YAML reads "$$" as "$", so every "$" is doubled before the identity token,
            // the only interpolation, is put in.
            var resolved = value.Replace("$", "$$", StringComparison.Ordinal)
                .Replace(ContainerAppSpec.IdentityClientIdToken, $"${{{identityLogical}.clientId}}", StringComparison.Ordinal);
            sb.Append("              - name: \"").Append(name).Append("\"\n")
                .Append("                value: ").Append(YamlQuote(resolved)).Append('\n');
        }
        foreach (var secret in app.Secrets.DistinctBy(s => s.Variable, StringComparer.Ordinal).OrderBy(s => s.Variable, StringComparer.Ordinal))
        {
            sb.Append("              - name: \"").Append(secret.Variable).Append("\"\n")
                .Append("                secretRef: \"").Append(secret.Name).Append("\"\n");
        }
        return sb.ToString();
    }

    private static string BuildSimpleEnvYaml(IReadOnlyDictionary<string, string> variables)
    {
        if (variables.Count == 0)
        {
            return "";
        }
        var sb = new StringBuilder("            env:\n");
        foreach (var (name, value) in variables.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            sb.Append("              - name: \"").Append(name).Append("\"\n")
                .Append("                value: ").Append(YamlQuote(value)).Append('\n');
        }
        return sb.ToString();
    }

    private static (string VolumeMounts, string Volumes) BuildVolumesYaml(VolumeMountSpec[] mounts)
    {
        if (mounts.Length == 0)
        {
            return ("", "");
        }
        var vm = new StringBuilder("            volumeMounts:\n");
        var vol = new StringBuilder("        volumes:\n");
        foreach (var mount in mounts)
        {
            vm.Append("              - volumeName: \"").Append(mount.Volume).Append("\"\n")
                .Append("                mountPath: \"").Append(mount.MountPath).Append("\"\n");
            vol.Append("          - name: \"").Append(mount.Volume).Append("\"\n")
                .Append("            storageType: AzureFile\n")
                .Append("            storageName: \"").Append(mount.EnvironmentStorage).Append("\"\n")
                .Append("            mountOptions: \"").Append(mount.MountOptions).Append("\"\n");
        }
        return (vm.ToString(), vol.ToString());
    }

    private static string DeterministicGuid(string input)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(input.ToLowerInvariant()));
        return new Guid(hash.AsSpan(0, 16)).ToString();
    }

    private static string BuildTagsYaml(IReadOnlyDictionary<string, string> tags, int indent)
    {
        if (tags.Count == 0)
        {
            return "";
        }
        var pad = new string(' ', indent);
        var sb = new StringBuilder();
        sb.Append(pad).Append("tags:\n");
        foreach (var (k, v) in tags.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            sb.Append(pad).Append("  \"").Append(k).Append("\": ").Append(YamlQuote(v)).Append('\n');
        }
        return sb.ToString();
    }

    private static string YamlQuote(string value)
        => JsonSerializer.Serialize(value, PulumiYamlJsonContext.Default.String);
}

[JsonSerializable(typeof(string))]
internal sealed partial class PulumiYamlJsonContext : JsonSerializerContext;
