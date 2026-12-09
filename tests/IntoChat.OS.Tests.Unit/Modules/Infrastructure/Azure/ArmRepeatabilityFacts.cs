using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Azure.Core;
using Azure.Core.Pipeline;

namespace IntoChat.OS.Modules.Microsoft.Azure.Tests.Unit;

public sealed class ArmRepeatabilityFacts
{
    [Fact]
    public async Task ArmAzure_KeyVaultSecretsAndGeneratorsAreIdempotentAndEnforceTenantsAndExternalFlags()
    {
        var ct = TestContext.Current.CancellationToken;

        Assert.Equal(48, Convert.FromBase64String(SecretGenerators.Generate(SecretGenerators.Base64(48))).Length);
        var p256Key = SecretGenerators.Generate(SecretGenerators.P256Pkcs8);
        using var ecdsa = System.Security.Cryptography.ECDsa.Create();
        ecdsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(SecretGenerators.P256PublicKey(p256Key)), out _);
        Assert.Equal(256, ecdsa.KeySize);
        Assert.Throws<ArgumentException>(() => SecretGenerators.Generate("base64:0"));
        Assert.Throws<ArgumentException>(() => SecretGenerators.Generate("rot13"));

        // Tenant lookup & explicit tenant
        using (var h1 = new AzureHttp())
        using (var c1 = new HttpClient(h1))
        {
            var arm = new ArmAzure(new Credential(), new HttpClientTransport(c1));
            var made = await arm.Ensure(AzureHttp.Subscription, new KeyVaultSpec { Name = "test-kv", ResourceGroup = "rg", Location = "polandcentral" }, ct);
            Assert.Equal((1, AzureHttp.SubscriptionTenant), (h1.SubscriptionReads, h1.LastVaultWrite?["properties"]?["tenantId"]?.GetValue<string>()));
            Assert.EndsWith("/providers/Microsoft.KeyVault/vaults/test-kv", made.Id, StringComparison.Ordinal);
        }

        using (var h2 = new AzureHttp())
        using (var c2 = new HttpClient(h2))
        {
            await new ArmAzure(new Credential(), new HttpClientTransport(c2)).Ensure(AzureHttp.Subscription,
                new KeyVaultSpec { Name = "test-kv", ResourceGroup = "rg", Location = "polandcentral", TenantId = "00000000-0000-0000-0000-000000000003" }, ct);
            Assert.Equal(0, h2.SubscriptionReads);
        }

        using (var h3 = new AzureHttp { Tenant = null })
        using (var c3 = new HttpClient(h3))
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => new ArmAzure(new Credential(), new HttpClientTransport(c3)).Ensure(
                AzureHttp.Subscription, new KeyVaultSpec { Name = "test-kv", ResourceGroup = "rg", Location = "polandcentral" }, ct));
            Assert.Null(h3.LastVaultWrite);
        }

        // Secret idempotency, generated secret retention, and external secret read-only check
        using (var h4 = new AzureHttp())
        using (var c4 = new HttpClient(h4))
        {
            var arm = new ArmAzure(new Credential(), new HttpClientTransport(c4));
            var extSpec = new SecretSpec { Name = "google-secret", Vault = "test-kv", External = true, Value = "ignored", Overwrite = true, ResourceGroup = "rg", Location = "polandcentral" };
            var extErr = await Assert.ThrowsAsync<InvalidOperationException>(() => arm.Ensure(AzureHttp.Subscription, extSpec, ct));
            Assert.Contains("az keyvault secret set --vault-name test-kv --name google-secret", extErr.Message, StringComparison.Ordinal);

            var genSpec = new SecretSpec { Name = "google-secret", Vault = "test-kv", Generator = SecretGenerators.Base64(32), ResourceGroup = "rg", Location = "polandcentral" };
            await arm.Ensure(AzureHttp.Subscription, genSpec, ct);
            var genVal = await arm.ReadSecret("test-kv", "google-secret", ct);
            await arm.Ensure(AzureHttp.Subscription, genSpec, ct);
            Assert.Equal((1, genVal), (h4.SecretWrites, await arm.ReadSecret("test-kv", "google-secret", ct)));

            var valSpec = new SecretSpec { Name = "google-secret", Vault = "test-kv", Value = "v2", Overwrite = true, ResourceGroup = "rg", Location = "polandcentral" };
            await arm.Ensure(AzureHttp.Subscription, valSpec, ct);
            await arm.Ensure(AzureHttp.Subscription, valSpec, ct);
            await arm.Ensure(AzureHttp.Subscription, valSpec with { Value = "v3", Overwrite = false }, ct);
            await arm.Ensure(AzureHttp.Subscription, extSpec, ct);
            Assert.Equal((2, "v2"), (h4.SecretWrites, await arm.ReadSecret("test-kv", "google-secret", ct)));
        }
    }

    [Fact]
    public async Task ArmAzure_ContainerAppsAndPostgresAreIdempotentPreserveCustomDomainsAndHandleRevisionModes()
    {
        var ct = TestContext.Current.CancellationToken;
        using var handler = new AzureHttp();
        using var client = new HttpClient(handler);
        var arm = new ArmAzure(new Credential(), new HttpClientTransport(client));

        var app = new ContainerAppSpec
        {
            Name = "test-api",
            ResourceGroup = "rg",
            Location = "polandcentral",
            Environment = "test-env",
            Identity = "test-id",
            Image = "acr.azurecr.io/api:1",
            Variables = new Dictionary<string, string> { ["B"] = "second", ["A"] = "first" },
        };
        await arm.Ensure(AzureHttp.Subscription, app, ct);
        await arm.Ensure(AzureHttp.Subscription, app with { Variables = new Dictionary<string, string> { ["A"] = "first", ["B"] = "second" } }, ct);
        Assert.Equal(1, handler.AppWrites);
        Assert.Equal("Single", handler.LastAppWrite?["properties"]?["configuration"]?["activeRevisionsMode"]?.GetValue<string>());

        handler.BindCustomDomain();
        await arm.Ensure(AzureHttp.Subscription, app with { Image = "acr.azurecr.io/api:2" }, ct);
        Assert.Equal(2, handler.AppWrites);
        Assert.Equal("api.test.intochat.io", handler.LastAppWrite?["properties"]?["configuration"]?["ingress"]?["customDomains"]?[0]?["name"]?.GetValue<string>());

        using (var multiHandler = new AzureHttp())
        using (var multiClient = new HttpClient(multiHandler))
        {
            var multiArm = new ArmAzure(new Credential(), new HttpClientTransport(multiClient));
            await multiArm.Ensure(AzureHttp.Subscription, app with { StopBeforeUpdate = true }, ct);
            Assert.Equal("Multiple", multiHandler.LastAppWrite?["properties"]?["configuration"]?["activeRevisionsMode"]?.GetValue<string>());
            Assert.Equal(100, multiHandler.LastAppWrite?["properties"]?["configuration"]?["ingress"]?["traffic"]?[0]?["weight"]?.GetValue<int>());
        }

        await arm.Ensure(AzureHttp.Subscription, new SecretSpec { Name = "pg-admin-pass", Vault = "test-kv", Value = "super-secret-pg-pass", Overwrite = true, ResourceGroup = "rg", Location = "polandcentral" }, ct);
        var pg = new PostgresSpec
        {
            Name = "test-pg",
            ResourceGroup = "rg",
            Location = "polandcentral",
            Vault = "test-kv",
            AdminPasswordSecret = "pg-admin-pass",
            AdminLogin = "pgadmin",
            Sku = "Standard_B1ms",
            Tier = "Burstable",
            Version = "16",
            StorageGb = 32,
        };
        var pg1 = await arm.Ensure(AzureHttp.Subscription, pg, ct);
        var pg2 = await arm.Ensure(AzureHttp.Subscription, pg, ct);
        Assert.Equal((pg1, 1, 1), (pg2, handler.PostgresWrites, handler.FirewallWrites));
        await arm.Ensure(AzureHttp.Subscription, pg with { StorageGb = 64 }, ct);
        Assert.Equal((2, 1), (handler.PostgresWrites, handler.FirewallWrites));

        var dbSpec = new PostgresDatabaseSpec { Name = "intochat", Server = "test-pg", ResourceGroup = "rg", Location = "polandcentral" };
        await arm.Ensure(AzureHttp.Subscription, dbSpec, ct);
        await arm.Ensure(AzureHttp.Subscription, dbSpec, ct);
        Assert.Equal(1, handler.PostgresDatabaseWrites);
    }

    private sealed class Credential : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) => new("offline-test-token", DateTimeOffset.UtcNow.AddHours(1));
        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) => ValueTask.FromResult(GetToken(requestContext, cancellationToken));
    }

    // Azure SDK requests cross a real HTTP transport; only the remote service is replaced.
    private sealed class AzureHttp : HttpMessageHandler
    {
        public const string Subscription = "00000000-0000-0000-0000-000000000001";
        public const string SubscriptionTenant = "00000000-0000-0000-0000-000000000002";
        private const string Group = "/subscriptions/" + Subscription + "/resourceGroups/rg";
        public const string CertificateId = Group + "/providers/Microsoft.App/managedEnvironments/test-env/managedCertificates/test-cert";
        private JsonObject? _app;
        private string? _secret;
        private JsonObject? _postgres;
        private JsonObject? _firewallRule;
        private JsonObject? _postgresDb;
        public int SecretWrites { get; private set; }
        public int AppWrites { get; private set; }
        public int PostgresWrites { get; private set; }
        public int FirewallWrites { get; private set; }
        public int PostgresDatabaseWrites { get; private set; }
        public JsonObject? LastAppWrite => _app;
        public JsonObject? LastPostgresWrite => _postgres;
        public JsonObject? LastFirewallWrite => _firewallRule;
        public int SubscriptionReads { get; private set; }
        public string? Tenant { get; init; } = SubscriptionTenant;
        public JsonObject? LastVaultWrite { get; private set; }

        public void BindCustomDomain()
        {
            _app!["properties"]!["configuration"]!["ingress"]!["customDomains"] = new JsonArray
            {
                new JsonObject { ["name"] = "api.test.intochat.io", ["bindingType"] = "SniEnabled", ["certificateId"] = CertificateId },
            };
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            var path = uri.AbsolutePath;
            JsonObject? result;
            if (uri.Host == "test-kv.vault.azure.net")
            {
                if (request.Headers.Authorization is null)
                {
                    var challenge = new HttpResponseMessage(HttpStatusCode.Unauthorized);
                    challenge.Headers.TryAddWithoutValidation("WWW-Authenticate", "Bearer authorization=\"https://login.windows.net/00000000-0000-0000-0000-000000000001\", resource=\"https://vault.azure.net\"");
                    return challenge;
                }
                if (request.Method == HttpMethod.Put)
                {
                    SecretWrites++;
                    _secret = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!["value"]!.GetValue<string>();
                }
                result = _secret is null ? null : new JsonObject { ["value"] = _secret, ["id"] = "https://test-kv.vault.azure.net/secrets/google-secret/version", ["attributes"] = new JsonObject { ["enabled"] = true } };
            }
            else if (path.Equals("/subscriptions/" + Subscription, StringComparison.OrdinalIgnoreCase))
            {
                Assert.Equal(HttpMethod.Get, request.Method);
                SubscriptionReads++;
                result = new JsonObject { ["id"] = "/subscriptions/" + Subscription, ["subscriptionId"] = Subscription, ["displayName"] = "Offline test", ["state"] = "Enabled" };
                if (Tenant is not null) { result["tenantId"] = Tenant; }
            }
            else if (path.Equals(Group + "/providers/Microsoft.KeyVault/vaults/test-kv", StringComparison.OrdinalIgnoreCase))
            {
                Assert.Equal(HttpMethod.Put, request.Method);
                LastVaultWrite = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!.AsObject();
                result = LastVaultWrite.DeepClone().AsObject();
                result["id"] = Group + "/providers/Microsoft.KeyVault/vaults/test-kv";
                result["name"] = "test-kv";
                result["properties"]!["provisioningState"] = "Succeeded";
                result["properties"]!["vaultUri"] = "https://test-kv.vault.azure.net/";
            }
            else if (path.Equals(Group, StringComparison.OrdinalIgnoreCase))
            {
                result = new JsonObject { ["id"] = Group, ["name"] = "rg", ["location"] = "polandcentral", ["properties"] = new JsonObject { ["provisioningState"] = "Succeeded" } };
            }
            else if (path.Contains("/managedEnvironments/", StringComparison.OrdinalIgnoreCase))
            {
                result = new JsonObject { ["id"] = Group + "/providers/Microsoft.App/managedEnvironments/test-env", ["name"] = "test-env", ["location"] = "polandcentral", ["properties"] = new JsonObject { ["provisioningState"] = "Succeeded" } };
            }
            else if (path.Contains("/userAssignedIdentities/", StringComparison.OrdinalIgnoreCase))
            {
                result = new JsonObject { ["id"] = Group + "/providers/Microsoft.ManagedIdentity/userAssignedIdentities/test-id", ["name"] = "test-id", ["location"] = "polandcentral", ["properties"] = new JsonObject { ["clientId"] = Subscription, ["principalId"] = Subscription } };
            }
            else if (path.Contains("/containerApps/", StringComparison.OrdinalIgnoreCase))
            {
                if (request.Method == HttpMethod.Put)
                {
                    AppWrites++;
                    _app = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!.AsObject();
                    _app["id"] = Group + "/providers/Microsoft.App/containerApps/test-api";
                    _app["name"] = "test-api";
                    _app["properties"]!["provisioningState"] = "Succeeded";
                }
                result = _app;
            }
            else if (path.Equals(Group + "/providers/Microsoft.DBforPostgreSQL/flexibleServers/test-pg", StringComparison.OrdinalIgnoreCase))
            {
                if (request.Method == HttpMethod.Put)
                {
                    PostgresWrites++;
                    _postgres = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!.AsObject();
                    _postgres["id"] = Group + "/providers/Microsoft.DBforPostgreSQL/flexibleServers/test-pg";
                    _postgres["name"] = "test-pg";
                    _postgres["type"] = "Microsoft.DBforPostgreSQL/flexibleServers";
                    _postgres["properties"]!["state"] = "Ready";
                    _postgres["properties"]!["fullyQualifiedDomainName"] = "test-pg.postgres.database.azure.com";
                }
                result = _postgres;
            }
            else if (path.Contains("/flexibleServers/test-pg/firewallRules/", StringComparison.OrdinalIgnoreCase))
            {
                if (request.Method == HttpMethod.Put)
                {
                    FirewallWrites++;
                    _firewallRule = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!.AsObject();
                    _firewallRule["id"] = path;
                    _firewallRule["name"] = path[(path.LastIndexOf('/') + 1)..];
                    _firewallRule["type"] = "Microsoft.DBforPostgreSQL/flexibleServers/firewallRules";
                }
                result = _firewallRule;
            }
            else if (path.Contains("/flexibleServers/test-pg/databases/", StringComparison.OrdinalIgnoreCase))
            {
                if (request.Method == HttpMethod.Put)
                {
                    PostgresDatabaseWrites++;
                    _postgresDb = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!.AsObject();
                    _postgresDb["id"] = path;
                    _postgresDb["name"] = path[(path.LastIndexOf('/') + 1)..];
                    _postgresDb["type"] = "Microsoft.DBforPostgreSQL/flexibleServers/databases";
                }
                result = _postgresDb;
            }
            else { throw new InvalidOperationException($"Unexpected Azure test request: {request.Method} {uri.GetLeftPart(UriPartial.Path)}"); }

            return new HttpResponseMessage(result is null ? HttpStatusCode.NotFound : HttpStatusCode.OK)
            {
                Content = new StringContent(result?.ToJsonString() ?? "{\"error\":{\"code\":\"NotFound\",\"message\":\"not found\"}}", Encoding.UTF8, "application/json"),
            };
        }
    }
}
