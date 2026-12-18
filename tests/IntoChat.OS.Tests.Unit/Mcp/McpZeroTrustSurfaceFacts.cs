using System.ComponentModel;
using System.Reflection;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Neurons;
using IntoChat.OS.Kernel.Mcp;
using IntoChat.OS.Kernel.Mcp.Tools;
using IntoChat.OS.Modules.Flutter.Screens;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Identity.Edge;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace IntoChat.OS.Tests.Unit.Mcp;

public sealed class McpZeroTrustSurfaceFacts
{
    [Fact]
    public void AddIntoChatOSMcp_EvenWithTrustLoopbackAgentsTrue_NeverRegistersConfirmationsDecide()
    {
        var services = new ServiceCollection();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{EdgeOptions.SectionName}:TrustLoopbackAgents"] = "true",
            })
            .Build();

        services.AddIntoChatOSMcp(config);

        var registeredTools = services
            .Where(d => d.ServiceType == typeof(McpServerTool))
            .ToList();

        Assert.NotEmpty(registeredTools);
        Assert.DoesNotContain(registeredTools, d =>
            d.ImplementationInstance is McpServerTool tool &&
            (string.Equals(tool.ProtocolTool.Name, ConfirmationTools.DecideName, StringComparison.Ordinal) ||
             string.Equals(tool.ProtocolTool.Name, ConfirmationTools.ListName, StringComparison.Ordinal)));
    }

    [Fact]
    public void ConfirmationTools_NeverExposesConfirmationsDecideTool()
    {
        var toolNames = typeof(ConfirmationTools)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Select(m => m.GetCustomAttribute<McpServerToolAttribute>()?.Name)
            .Where(name => name is not null)
            .ToList();

        Assert.DoesNotContain(ConfirmationTools.DecideName, toolNames);
    }

    [Fact]
    public void McpCaller_Acting_LoopbackSession_IsAlwaysStampedAsAgentNeverPerson()
    {
        var edge = CreateEdgeAuthority();
        var brainId = new BrainId("brain-zero-trust");
        var ownerCaller = edge.Person("p-1", "a-1", brainId, "main");
        var session = new EdgeSession(ownerCaller, CallerProofKinds.Loopback);
        var http = new DefaultHttpContext();

        var acting = McpCaller.Acting(edge, http, session);

        Assert.IsType<Actor.Agent>(acting.Actor);
        Assert.False(acting.IsPersonInPerson(brainId));
        Assert.Equal("mcp", acting.Conversation);
        Assert.Equal(brainId, acting.Brain);
    }

    [Fact]
    public async Task ScreenTools_List_FiltersThroughCapabilityPolicy()
    {
        var edge = CreateEdgeAuthority();
        var brainId = new BrainId("brain-screen-filter");
        var ownerCaller = edge.Person("p-1", "a-1", brainId, "main");
        var http = new DefaultHttpContext();
        EdgeSession.Set(http, new EdgeSession(ownerCaller, CallerProofKinds.Loopback));
        var accessor = new HttpContextAccessor { HttpContext = http };
        var mcpCaller = new McpCaller(accessor, Options.Create(new AuthOptions()), null!, edge);

        ScreenSummary[] screens =
        [
            new("settings", "Settings", "BuiltInApp", true, false, 0, "main"),
            new("secret_internal", "Secret Internal", "BuiltInApp", true, false, 0, "main"),
            new("tasks", "Tasks", "BuiltInApp", true, false, 0, "main"),
        ];
        var directory = new FakeScreenDirectory(screens);
        var proxies = new FakeNeuronProxies(directory);
        var policy = new AllowSetCapabilityPolicy(["settings", "tasks"]);

        var tools = new ScreenTools(proxies, mcpCaller, NullLogger<ScreenTools>.Instance, policy);
        var result = await tools.List(TestContext.Current.CancellationToken);

        Assert.NotEqual(true, result.IsError);
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        using var doc = JsonDocument.Parse(text);
        var appIds = doc.RootElement.EnumerateArray().Select(e => e.GetProperty("appId").GetString()).ToList();

        Assert.Equal(["settings", "tasks"], appIds);
        Assert.DoesNotContain("secret_internal", appIds);
    }

    [Theory]
    [InlineData(typeof(NeuronTools))]
    [InlineData(typeof(InternalPageTools))]
    public void HardenedMcpTools_ReturnCallToolResult_AndDescribeAllParameters(Type toolType)
    {
        var toolMethods = toolType
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => m.GetCustomAttribute<McpServerToolAttribute>() is not null)
            .ToList();

        Assert.NotEmpty(toolMethods);
        foreach (var method in toolMethods)
        {
            Assert.Equal(typeof(Task<CallToolResult>), method.ReturnType);
            foreach (var parameter in method.GetParameters())
            {
                if (parameter.ParameterType == typeof(CancellationToken))
                {
                    continue;
                }

                var description = parameter.GetCustomAttribute<DescriptionAttribute>();
                Assert.False(
                    string.IsNullOrWhiteSpace(description?.Description),
                    $"{toolType.Name}.{method.Name} parameter '{parameter.Name}' must have a non-empty [Description].");
            }
        }
    }

    private static EdgeAuthority CreateEdgeAuthority()
    {
        var factory = typeof(EdgeAuthority).GetMethod("CreateInternal", BindingFlags.Static | BindingFlags.NonPublic)!;
        return (EdgeAuthority)factory.Invoke(null, [null])!;
    }

    private sealed class AllowSetCapabilityPolicy(IEnumerable<string> allowedAppIds) : IBrainCapabilityPolicy
    {
        private readonly HashSet<string> _allowed = new(allowedAppIds, StringComparer.Ordinal);

        public CapabilityDecision Evaluate(
            BrainResidency residency,
            BrainCapability capability,
            string? resource = null,
            int trialTurnsUsed = 0)
            => Decide(capability, resource);

        public ValueTask<CapabilityDecision> EvaluateAsync(
            string brainId,
            BrainCapability capability,
            string? resource = null,
            CancellationToken cancellationToken = default)
            => ValueTask.FromResult(Decide(capability, resource));

        private CapabilityDecision Decide(BrainCapability capability, string? resource)
        {
            var isAllowed = resource is not null && _allowed.Contains(resource);
            return isAllowed
                ? CapabilityDecision.Allow(capability, resource)
                : new CapabilityDecision(false, true, CapabilityDecision.ClaimRequiredCode, "denied by test policy", capability, resource);
        }
    }

    private sealed class FakeNeuronProxies(IScreenDirectory directory) : INeuronProxies
    {
        public T Get<T>(NeuronId id) where T : class
        {
            if (typeof(T) == typeof(IScreenDirectory))
            {
                return (T)(object)directory;
            }

            throw new NotSupportedException($"Unexpected proxy type {typeof(T).Name}");
        }
    }

    private sealed class FakeScreenDirectory(ScreenSummary[] screens) : IScreenDirectory
    {
        public Task<ScreenSummary[]> List() => Task.FromResult(screens);

        public Task<ScreenSnapshot?> Read(string appId, string instanceId = "main")
            => throw new NotSupportedException();

        public Task<ScreenActionResult> Act(string appId, string key, string? value = null, long? generation = null, string instanceId = "main")
            => throw new NotSupportedException();
    }
}
