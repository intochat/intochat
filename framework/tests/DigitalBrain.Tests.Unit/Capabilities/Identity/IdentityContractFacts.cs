using System.Reflection;
using System.Text.Json;

namespace DigitalBrain.Capabilities.Identity.Tests.Unit;

public sealed class IdentityContractFacts
{
    private static readonly Member Owner = new()
    {
        PrincipalId = "p-1",
        AccountId = "a-1",
        BrainId = "b-1",
        Role = MemberRole.Owner,
        DisplayName = "Ada",
    };

    [Fact]
    public void IdentityV1ContractsEnforceCapabilitiesMembersCancellationTokensAndZeroAspNetLeakage()
    {
        foreach (var contract in new[] { typeof(IIdentity), typeof(IGrants) })
        {
            var attribute = contract.GetCustomAttribute<CapabilityAttribute>();
            Assert.NotNull(attribute);
            Assert.Equal(Capability.Identity.V1, attribute.Id);
        }

        string[] client =
        [
            "ReadAccount", "OwnerOfBrain", "EnsureAccount", "CreateBrain", "EnsureBrain", "ProvisionOwner", "IsRegistered",
            "RegisterPrincipal", "CompleteRegistration", "BrainsOf", "KindOf", "BrainExists", "Membership", "EnsureMember",
            "RemoveMember", "RemovePrincipalMember", "Authorize", "ListGrants", "GrantAsOwner", "RevokeAsOwner",
        ];
        var names = typeof(IIdentity).GetMethods().Concat(typeof(IGrants).GetMethods()).Select(method => method.Name).ToHashSet(StringComparer.Ordinal);
        Assert.All(client, name => Assert.Contains(name, names));
        Assert.Equal(client.Length, names.Count);
        Assert.Equal(["Authorize", "GrantAsOwner", "ListGrants", "RevokeAsOwner"], typeof(IGrants).GetMethods().Select(method => method.Name).Order(StringComparer.Ordinal));

        var allMethods = typeof(IIdentity).GetMethods().Concat(typeof(IGrants).GetMethods()).Concat(typeof(ISignInHandler).GetMethods()).ToArray();
        var types = allMethods.SelectMany(method => method.GetParameters().Select(parameter => parameter.ParameterType).Append(method.ReturnType));
        Assert.DoesNotContain(types, type => type.Name.Contains("Caller", StringComparison.Ordinal) || type.Name.Contains("HttpContext", StringComparison.Ordinal));
        foreach (var method in allMethods)
        {
            Assert.Equal(typeof(CancellationToken), method.GetParameters()[^1].ParameterType);
        }

        var assembly = typeof(IIdentity).Assembly;
        Assert.DoesNotContain(assembly.GetTypes(), type => type.Name == "ISessionIssuer");
        Assert.DoesNotContain(assembly.GetReferencedAssemblies(), reference => reference.Name!.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal));
        var exposed = assembly.GetExportedTypes()
            .SelectMany(type => type.GetMethods().SelectMany(method => method.GetParameters().Select(p => p.ParameterType).Append(method.ReturnType)));
        Assert.DoesNotContain(exposed, type => type.Namespace?.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void IdentityRecordsEnumsGrantsAndDecisionsRoundTripAndEnforceCoverageRules()
    {
        var account = new Account { AccountId = "a-1", Name = "Ada", OwnerPrincipalId = "p-1", CreatedAt = DateTimeOffset.UnixEpoch };
        Assert.Equal(account, JsonSerializer.Deserialize<Account>(JsonSerializer.Serialize(account)));
        Assert.Equal(Owner, JsonSerializer.Deserialize<Member>(JsonSerializer.Serialize(Owner)));
        var provision = new BrainProvision(Owner, NewBrain: true);
        Assert.Equal(provision, JsonSerializer.Deserialize<BrainProvision>(JsonSerializer.Serialize(provision)));
        var entry = new BrainEntry("b-1", BrainKind.Circle);
        Assert.Equal(entry, JsonSerializer.Deserialize<BrainEntry>(JsonSerializer.Serialize(entry)));

        Assert.Equal([0, 1, 2], Enum.GetValues<MemberRole>().Select(value => (int)value));
        Assert.Equal([0, 1], Enum.GetValues<BrainKind>().Select(value => (int)value));
        Assert.Equal([0, 1, 2], Enum.GetValues<GrantMode>().Select(value => (int)value));
        Assert.Equal(7, Enum.GetValues<CallDenial>().Length);
        Assert.Equal(["PrincipalId", "AccountId", "BrainId", "Role", "DisplayName", "JoinedAt"], typeof(Member).GetProperties().Select(p => p.Name));

        static Grant Always(bool revoked = false) => new()
        {
            AppId = "notes",
            SemanticTypeId = "person.birthDate",
            Mode = GrantMode.Always,
            WorkspaceId = "b-1",
            Revoked = revoked,
        };

        var grant = Always();
        Assert.False(grant.Revoked);
        Assert.Null(grant.ConversationId);
        Assert.Equal(grant, JsonSerializer.Deserialize<Grant>(JsonSerializer.Serialize(grant)));

        (GrantMode Mode, string? GrantChat, string? CallChat, bool Expected)[] cases =
        [
            (GrantMode.Always, null, "c-9", true),
            (GrantMode.Once, null, "c-9", true),
            (GrantMode.ThisChat, "c-9", "c-9", true),
            (GrantMode.ThisChat, "c-9", "c-1", false),
            (GrantMode.ThisChat, "c-9", null, false),
        ];
        foreach (var (mode, grantChat, callChat, expected) in cases)
        {
            var g = Always() with { Mode = mode, ConversationId = grantChat };
            Assert.Equal(expected, g.Covers("notes", "person.birthDate", "b-1", callChat));
        }

        Assert.False(Always(revoked: true).Covers("notes", "person.birthDate", "b-1", null));
        Assert.False(Always().Covers("other", "person.birthDate", "b-1", null));
        Assert.False(Always().Covers("notes", "person.name", "b-1", null));
        Assert.False(Always().Covers("notes", "person.birthDate", "b-2", null));

        Assert.True(CallDecision.Allow().Allowed);
        var denied = CallDecision.Deny(CallDenial.MissingGrant, "no grant for person.birthDate");
        Assert.False(denied.Allowed);
        Assert.Equal(CallDenial.MissingGrant, denied.Denial);
        Assert.Equal("no grant for person.birthDate", denied.Explanation);

        var request = new CallRequest { TargetNeuron = "notes", Operation = "Read" };
        Assert.Empty(request.SemanticTypeIds);
        Assert.DoesNotContain(typeof(CallRequest).GetProperties(), property => property.Name.Contains("Caller", StringComparison.Ordinal));
    }
}
