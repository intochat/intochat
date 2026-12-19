using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Azure;
using Azure.Core;
using Azure.Core.Pipeline;
using Azure.Identity;
using Azure.ResourceManager;
using Azure.ResourceManager.Authorization;
using Azure.ResourceManager.Authorization.Models;
using Azure.ResourceManager.ManagedServiceIdentities;
using Azure.ResourceManager.Resources;
using Azure.Security.KeyVault.Secrets;

namespace IntoChat.OS.Modules.Microsoft.Azure;

public sealed class ArmAzure : IAzureArm
{
    private readonly TokenCredential _credential;
    private readonly HttpPipelineTransport? _transport;
    private readonly TimeProvider _timeProvider;
    private readonly Lazy<ArmClient> _client;

    public ArmAzure() : this(new DefaultAzureCredential(), null, TimeProvider.System) { }

    internal ArmAzure(TokenCredential credential, HttpPipelineTransport? transport, TimeProvider? timeProvider = null)
    {
        _credential = credential;
        _transport = transport;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _client = new(() => new ArmClient(_credential, null, transport is null ? null : new ArmClientOptions { Transport = transport }));
    }

    private ArmClient Client => _client.Value;

    public async Task<ResourceRef> Ensure(string subscription, ResourceSpec spec, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var sub = Subscription(subscription);
        var location = new AzureLocation(spec.Location);
        if (spec is ResourceGroupSpec group)
        {
            return await EnsureResourceGroupAsync(sub, group, location, ct);
        }

        var rg = (await sub.GetResourceGroupAsync(spec.ResourceGroup, ct)).Value;
        return await EnsureScopedResourceAsync(sub, rg, spec, location, ct);
    }

    public async Task<ResourceRef?> Read(string subscription, ResourceRef resource, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(resource);
        try
        {
            var found = await Client.GetGenericResource(new ResourceIdentifier(resource.Id)).GetAsync(ct);
            return resource with { Id = found.Value.Id.ToString() };
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }

    public async Task Remove(string subscription, ResourceRef resource, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(resource);
        try
        {
            _ = await Client.GetGenericResource(new ResourceIdentifier(resource.Id)).DeleteAsync(WaitUntil.Completed, ct);
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return;
        }
    }

    public async Task<ResourceRef[]> List(string subscription, string tagValue, CancellationToken ct)
    {
        var found = new List<ResourceRef>();
        var filter = $"tagName eq '{AzureTags.ManagedBy}' and tagValue eq '{AzureTags.ManagedByValue}'";
        await foreach (var resource in Subscription(subscription).GetGenericResourcesAsync(filter, cancellationToken: ct))
        {
            var tags = resource.Data.Tags;
            var hasTag = (tags.TryGetValue(AzureTags.Env, out var env) && env == tagValue)
                || (tags.TryGetValue(AzureTags.Owner, out var owner) && owner == tagValue);
            if (hasTag)
            {
                found.Add(new ResourceRef(resource.Id.ToString(), resource.Data.ResourceType.ToString(), resource.Id.Name, resource.Id.ResourceGroupName ?? ""));
            }
        }

        return [.. found];
    }

    public async Task<string?> ReadSecret(string vault, string name, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(vault);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return (await ArmVaultSecrets.FindSecret(Secrets(vault), name, ct))?.Value;
    }

    public async ValueTask<string> CurrentPrincipalObjectId(CancellationToken ct)
    {
        var token = await _credential.GetTokenAsync(new TokenRequestContext(["https://management.azure.com/.default"]), ct);
        var parts = token.Token.Split('.');
        if (parts.Length < 2)
        {
            throw new InvalidOperationException("Current token credential returned an invalid JWT format.");
        }

        var base64 = parts[1].Replace('-', '+').Replace('_', '/');
        base64 += (base64.Length % 4) switch { 2 => "==", 3 => "=", _ => "" };
        using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(base64)));
        if (doc.RootElement.TryGetProperty("oid", out var oidProp) && oidProp.GetString() is { Length: > 0 } oid)
        {
            return oid;
        }

        throw new InvalidOperationException("Current token credential does not contain an 'oid' claim.");
    }

    public Task ImportImage(
        string subscription,
        string targetGroup,
        string targetRegistry,
        string sourceRegistryResourceId,
        string sourceImage,
        CancellationToken ct)
        => ArmDataAndVault.ImportImageAsync(
            Subscription(subscription),
            targetGroup,
            targetRegistry,
            sourceRegistryResourceId,
            sourceImage,
            ct);

    internal static async Task<ResourceRef> EnsureArmResourceAsync<TResource>(
        ResourceSpec spec,
        Task<ArmOperation<TResource>> createOrUpdate,
        Func<TResource, ResourceIdentifier> getId,
        Func<TResource, string>? getEndpoint = null)
    {
        var made = await createOrUpdate;
        var resource = made.Value;
        var result = Ref(getId(resource), spec, spec.Name);
        return getEndpoint is null ? result : result with { Endpoint = getEndpoint(resource) };
    }

    internal static ResourceRef Ref(ResourceIdentifier id, ResourceSpec spec, string name) =>
        new(id.ToString(), spec.Kind, name, spec.ResourceGroup);

    internal static void ApplyTags(ResourceSpec spec, IDictionary<string, string> tags)
    {
        foreach (var (name, value) in AzureTags.Merge(spec))
        {
            tags[name] = value;
        }
    }

    internal static string GrantName(string scope, Guid principal, string role)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{scope}|{principal}|{role}".ToLowerInvariant()));
        return new Guid(hash.AsSpan(0, 16)).ToString();
    }

    private Task<ResourceRef> EnsureScopedResourceAsync(
        SubscriptionResource sub,
        ResourceGroupResource rg,
        ResourceSpec spec,
        AzureLocation location,
        CancellationToken ct)
        => spec switch
        {
            IdentitySpec identity => ArmDataAndVault.EnsureIdentity(rg, identity, location, ct),
            LogWorkspaceSpec workspace => ArmDataAndVault.EnsureWorkspace(rg, workspace, location, ct),
            StorageAccountSpec account => ArmDataAndVault.EnsureStorage(rg, account, location, ct),
            FileShareSpec share => ArmDataAndVault.EnsureShare(rg, share, ct),
            BlobContainerSpec container => ArmDataAndVault.EnsureContainer(rg, container, ct),
            KeyVaultSpec vault => ArmVaultSecrets.EnsureVault(sub, rg, vault, location, ct),
            SecretSpec secret => ArmVaultSecrets.EnsureSecret(Secrets(secret.Vault), secret, ct),
            ManagedEnvironmentSpec env => ArmContainerApps.EnsureEnvironment(rg, env, location, ct),
            ContainerAppSpec app => ArmContainerApps.EnsureApp(rg, app, location, _timeProvider, ct),
            RoleGrantSpec grant => EnsureGrant(rg, grant, ct),
            NetworkSecurityGroupSpec nsg => ArmDataAndVault.EnsureNetworkSecurityGroup(rg, nsg, location, ct),
            VirtualNetworkSpec vnet => ArmDataAndVault.EnsureVirtualNetwork(rg, vnet, location, ct),
            SubnetSpec subnet => ArmDataAndVault.EnsureSubnet(rg, subnet, ct),
            RegistrySpec registry => ArmDataAndVault.EnsureRegistry(rg, registry, location, ct),
            PostgresSpec postgres => ArmDataAndVault.EnsurePostgres(rg, postgres, Secrets(postgres.Vault), location, ct),
            PostgresDatabaseSpec db => ArmDataAndVault.EnsurePostgresDatabase(rg, db, ct),
            _ => throw new NotSupportedException($"Azure resource kind '{spec.Kind}' is not supported."),
        };

    private SubscriptionResource Subscription(string subscription) =>
        Client.GetSubscriptionResource(SubscriptionResource.CreateResourceIdentifier(subscription));

    private SecretClient Secrets(string vault) =>
        new(new Uri($"https://{vault}.vault.azure.net/"), _credential,
            _transport is null ? null : new SecretClientOptions { Transport = _transport });

    private static Task<ResourceRef> EnsureResourceGroupAsync(
        SubscriptionResource sub,
        ResourceGroupSpec group,
        AzureLocation location,
        CancellationToken ct)
    {
        var data = new ResourceGroupData(location);
        ApplyTags(group, data.Tags);
        return EnsureArmResourceAsync(
            group,
            sub.GetResourceGroups().CreateOrUpdateAsync(WaitUntil.Completed, group.Name, data, ct),
            static r => r.Id);
    }

    private async Task<ResourceRef> EnsureGrant(ResourceGroupResource rg, RoleGrantSpec spec, CancellationToken ct)
    {
        var principal = Guid.TryParse(spec.Principal, out var id)
            ? id
            : (await rg.GetUserAssignedIdentityAsync(spec.Principal, ct)).Value.Data.PrincipalId
                ?? throw new InvalidOperationException($"Identity '{spec.Principal}' has no principal id.");
        var definition = $"/subscriptions/{rg.Id.SubscriptionId}/providers/Microsoft.Authorization/roleDefinitions/{spec.RoleDefinitionId}";
        var content = new RoleAssignmentCreateOrUpdateContent(new ResourceIdentifier(definition), principal)
        {
            PrincipalType = RoleManagementPrincipalType.ServicePrincipal,
        };
        var assignments = Client.GetRoleAssignments(new ResourceIdentifier(spec.Scope));
        return await EnsureArmResourceAsync(
            spec,
            assignments.CreateOrUpdateAsync(WaitUntil.Completed, GrantName(spec.Scope, principal, spec.RoleDefinitionId), content, ct),
            static r => r.Id);
    }
}
