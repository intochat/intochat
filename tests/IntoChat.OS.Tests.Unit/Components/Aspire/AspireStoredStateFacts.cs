using System.Reflection;
using System.Text;
using DigitalBrain.Invocation;
using IntoChat.Aspire;
using IntoChat.OS.Host.Kernel;
using Orleans;

namespace IntoChat.OS.Tests.Unit.Components.Aspire;

// Frozen stored state of the Aspire module. A neuron's state is written through RuntimeProtocol as JSON with no type name
// (KernelState.Write; the Orleans runtime's BrainLog and the local file store use the same bytes), so the JSON files pin what
// is on disk. UPDATE_GOLDEN=1 rewrites the files.
public sealed class AspireStoredStateFacts
{
    private const string Namespace = "IntoChat.Aspire";
    private static readonly DateTimeOffset At = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

    private static AspireTelemetryState Telemetry() => new(
        [new AspireLogEntry(At, "api", "Information", "started", null), new AspireLogEntry(At.AddSeconds(1), "api", "Error", "failed", "System.InvalidOperationException: boom")],
        [new AspireTraceSpan("t1", "s1", "api", "GET /", "Ok", 1500, null), new AspireTraceSpan("t1", "s2", "api", "POST /x", "Error", 2500, "timeout")]);

    private static AspireTelemetryState TelemetryWithPendingCommand() => Telemetry() with
    {
        PendingCommands = [new AspirePendingCommand("aspire.command:web-searxng:resource-restart:0123456789abcdef0123456789abcdef", "web-searxng", "web-searxng", "resource-restart", At)],
    };

    private static byte[] Journal(object value) => RuntimeProtocol.SerializeToUtf8Bytes(value, value.GetType());

    private static string Golden(string name) => Path.Combine(AppContext.BaseDirectory, "AspireGolden", name);

    private static bool Updating => Environment.GetEnvironmentVariable("UPDATE_GOLDEN") == "1";

    private static void Pin(string name, byte[] actual)
    {
        Assert.NotEmpty(actual);
        if (Updating)
        {
            var source = Path.Combine(Path.GetDirectoryName(IntoChat.OS.Aspire.Hosting.Tests.Unit.DeploymentSnapshot.ProjectPath("IntoChat.OS.Tests.Unit"))!, "Components", "Aspire", "Golden", name);
            Directory.CreateDirectory(Path.GetDirectoryName(source)!);
            File.WriteAllBytes(source, actual);
            Directory.CreateDirectory(Path.GetDirectoryName(Golden(name))!);
            File.WriteAllBytes(Golden(name), actual);
            return;
        }
        Assert.True(File.Exists(Golden(name)), $"Golden file {name} is missing; run with UPDATE_GOLDEN=1 once.");
        Assert.Equal(File.ReadAllBytes(Golden(name)), actual);
    }

    private static T ReadJournal<T>(string name) where T : class
        => (T)RuntimeProtocol.Deserialize(File.ReadAllBytes(Golden(name)), typeof(T))!;

    [Fact]
    public void TheTelemetryStateIsStoredAsFrozenJson()
    {
        Pin("AspireTelemetryState.json", Journal(Telemetry()));
        var read = ReadJournal<AspireTelemetryState>("AspireTelemetryState.json");
        Assert.Equivalent(Telemetry(), read, strict: true);
    }

    [Fact]
    public void TheTelemetryStateWithAPendingCommandIsStoredAsFrozenJson()
    {
        Pin("AspireTelemetryState.pending.json", Journal(TelemetryWithPendingCommand()));
        var read = ReadJournal<AspireTelemetryState>("AspireTelemetryState.pending.json");
        Assert.Equivalent(TelemetryWithPendingCommand(), read, strict: true);
        Assert.Equal(TelemetryWithPendingCommand().PendingCommands, read.PendingCommands);
    }

    [Fact]
    public void NoStoredFormNamesAClrTypeOrAssembly()
    {
        foreach (var name in new[] { "AspireTelemetryState.json", "AspireTelemetryState.pending.json" })
        {
            Assert.True(File.Exists(Golden(name)), $"Golden file {name} is missing; run with UPDATE_GOLDEN=1 once.");
            var text = Encoding.UTF8.GetString(File.ReadAllBytes(Golden(name)));
            Assert.DoesNotContain("IntoChat", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Modules.Microsoft", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void EverySerializableAspireTypeHasAnAlias()
    {
        var types = typeof(IAspire).Assembly.GetTypes()
            .Concat(typeof(AspireModule).Assembly.GetTypes())
            .Distinct()
            .Where(type => type.Namespace is { } ns && (ns == Namespace || ns.StartsWith(Namespace + ".", StringComparison.Ordinal)))
            .Where(type => type.GetCustomAttribute<GenerateSerializerAttribute>(inherit: false) is not null)
            .ToArray();

        var missing = types.Where(type => string.IsNullOrWhiteSpace(type.GetCustomAttribute<AliasAttribute>(inherit: false)?.Alias)).Select(type => type.FullName).ToArray();
        Assert.True(missing.Length == 0, "Serializable types without [Alias]: " + string.Join(", ", missing));
    }

    [Theory]
    [InlineData("aspire", typeof(IAspire))]
    public void TheContractsResolveByAlias(string alias, Type expected)
    {
        var compiled = new CompiledTypes([typeof(IAspire).Assembly]);

        var entry = Assert.Single(compiled.Entries, entry => entry.Alias == alias);
        var contract = compiled.Contract(entry.Name);

        Assert.Same(expected, contract);
    }
}
