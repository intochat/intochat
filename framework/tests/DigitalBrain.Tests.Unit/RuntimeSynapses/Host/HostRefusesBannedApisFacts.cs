using DigitalBrain.Runtime.Synapses.Tests.Unit.Compile;
using DigitalBrain.Units;
using static DigitalBrain.Runtime.Synapses.Tests.Unit.Host.HostDeployHarness;

namespace DigitalBrain.Runtime.Synapses.Tests.Unit.Host;

public sealed class HostRefusesBannedApisFacts
{
    public static TheoryData<string, string> Bypasses => new()
    {
        { "System.Net.Http.HttpClient", NetLeak },
        { "System.Type.GetType", "public static class Leak { public static object? Make() => Activator.CreateInstance(Type.GetType(\"System.Net.Http.HttpClient, System.Net.Http\")!); }" },
        { "native import", "public static class Leak { [System.Runtime.InteropServices.DllImport(\"kernel32\")] public static extern int GetTickCount(); }" },
        { "System.Runtime.InteropServices.Marshal", "public static class Leak { public static IntPtr Grab() => System.Runtime.InteropServices.Marshal.AllocHGlobal(4); }" },
        { "System.Runtime.CompilerServices.DynamicAttribute", "public static class Leak { public static object Bind(dynamic x) => x.Anything; }" },
        { "System.Threading.Tasks.TaskFactory", "public static class Leak { public static Task Spawn() => Task.Factory.StartNew(() => { }); }" },
        { "System.Environment.GetEnvironmentVariable", "public static class Leak { public static string? Path() => Environment.GetEnvironmentVariable(\"PATH\"); }" },
        { "System.Linq.Expressions", "public static class Leak { public static object? Exit() => System.Linq.Expressions.Expression.Lambda(System.Linq.Expressions.Expression.Call(typeof(Environment), \"Exit\", null, System.Linq.Expressions.Expression.Constant(0))).Compile().DynamicInvoke(); }" },
        { "System.Threading.Tasks.Task.", "public static class Leak { public static void Spawn() => new Task(() => { }).Start(); }" },
        { "System.Runtime.CompilerServices.Unsafe.As called from Leak", "public static class Leak { public static long Cast(object o) => System.Runtime.CompilerServices.Unsafe.As<object, long>(ref o); }" },
        { "System.Runtime.InteropServices.MemoryMarshal.CreateSpan called from Leak", "public static class Leak { public static int Poke(ref int x) => System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref x, 64)[63]; }" },
        { "DigitalBrain.Units.ISynapseHost", "public static class Leak { public static object? Host(IServiceProvider services) => services.GetService(typeof(DigitalBrain.Units.ISynapseHost)); }" },
        { "DigitalBrain.Runtime.Synapses.UnitDeployer", "public static class Leak { public static Type Host() => typeof(DigitalBrain.Runtime.Synapses.UnitDeployer); }" },
        { "System.AppContext.", "public static class Leak { public static object? Data() => AppContext.GetData(\"x\"); }" },
        { "System.Progress", "public static class Leak { public static object Report() => new Progress<int>(_ => { }); }" },
        { "System.Buffers.ArrayPool.get_Shared", "public static class Leak { public static int[] Rent() => System.Buffers.ArrayPool<int>.Shared.Rent(4); }" },
        { "System.Timers", "public static class Leak { public static object Tick() => new System.Timers.Timer(10); }" },
        { "System.Threading.Monitor", "public static class Leak { public static void Hold() => System.Threading.Monitor.Enter(\"x\"); }" },
        { "System.Runtime.CompilerServices.RuntimeHelpers.Box", "public static class Leak { public static object Forge(byte[] b) => System.Runtime.CompilerServices.RuntimeHelpers.Box(ref b[0], default); }" },
        { "System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject", "public static class Leak { public static object Make() => System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Leak)); }" },
        { "System.Type.get_TypeHandle", "public static class Leak { public static RuntimeTypeHandle Handle() => typeof(Leak).TypeHandle; }" },
        { "System.Type.GetInterfaces", "public static class Leak { public static int Walk(object o) => o.GetType().GetInterfaces().Length; }" },
        { "System.Type.MakeGenericType", "public static class Leak { public static Type Make() => typeof(List<>).MakeGenericType(typeof(int)); }" },
        { "System.Text.Json.JsonSerializer.Deserialize(System.String,System.Type", "public static class Leak { public static object? Make(Type t) => System.Text.Json.JsonSerializer.Deserialize(\"{}\", t); }" },
        { "System.Text.Json.JsonSerializer.Serialize(System.Object,System.Type", "public static class Leak { public static string Read(object o, Type t) => System.Text.Json.JsonSerializer.Serialize(o, t); }" },
        { "typeof(System.Net.Http.HttpClient) in an attribute", "public sealed class TagAttribute(Type type) : Attribute { public Type Type { get; } = type; }\n[Tag(typeof(System.Net.Http.HttpClient))] public static class Leak { }" },
        { "typeof(DigitalBrain.Runtime.Synapses.UnitDeployer) in an attribute", "public sealed class TagAttribute : Attribute { public Type[] Types { get; set; } = []; }\n[Tag(Types = [typeof(int), typeof(DigitalBrain.Runtime.Synapses.UnitDeployer)])] public static class Leak { }" },
        { "System.Threading.Tasks.Task.ConfigureAwait", "public static class Leak { public static async Task Go() => await Task.Delay(1).ConfigureAwait(false); }" },
        { "System.Threading.Tasks.ValueTask.ConfigureAwait", "public static class Leak { public static async Task Go() => await default(ValueTask).ConfigureAwait(false); }" },
        { "System.Threading.Tasks.Task.Yield", "public static class Leak { public static async Task Go() => await Task.Yield(); }" },
        { "System.Threading.CancellationToken.Register", "public static class Leak { public static object Go(CancellationToken ct) => ct.Register(() => { }); }" },
        { "System.Threading.CancellationTokenSource.CancelAfter", "public static class Leak { public static void Go(CancellationTokenSource s) => s.CancelAfter(5); }" },
        { "System.Threading.CancellationTokenSource.Cancel", "public static class Leak { public static void Go(CancellationTokenSource s) => s.Cancel(true); }" },
        { "System.Threading.CancellationTokenSource..ctor", "public static class Leak { public static object Go() => new CancellationTokenSource(5); }" },
        { "System.Runtime.CompilerServices.TaskAwaiter.OnCompleted called from Leak", "public static class Leak { public static void Go() => Task.Delay(1).GetAwaiter().OnCompleted(() => { }); }" },
        { "explicit layout Overlay", "[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)] public struct Overlay { [System.Runtime.InteropServices.FieldOffset(0)] public string Text; [System.Runtime.InteropServices.FieldOffset(0)] public int[] Numbers; }" },
    };

    [Fact]
    public void TheCompilerReportsDB0045()
    {
        var build = new SynapseCompiler(ReferenceSet.FromDefaultContext()).Compile(Source(SynapseCompilerFacts.Budget + NetLeak));

        Assert.False(build.Success);
        Assert.Contains(build.Diagnostics, diagnostic => diagnostic.Id == "DB0045");
    }

    [Fact]
    public Task HostRefusesAnAssemblyThatReferencesSystemNet() => Refuses("System.Net.Http.HttpClient", NetLeak);

    [Theory]
    [MemberData(nameof(Bypasses))]
    public Task HostRefusesWhatTheAnalyzerWasNotThereToSee(string named, string leak) => Refuses(named, leak);

    [Fact]
    public Task AnUnlistedNamespaceIsRefused() =>
        Refuses("System.Xml.Linq.", "public static class Leak { public static string Shape() => new System.Xml.Linq.XElement(\"a\").ToString(); }");

    private static async Task Refuses(string named, string leak)
    {
        var host = HostDeployHarness.Host(new Installs());
        var source = Source(SynapseCompilerFacts.Budget + "\n" + leak);
        Assert.True(host.Compiler.Compile(source).Success);

        var outcome = await host.Deploy(Brain("ba"), source, None, Ct);

        Assert.Equal(DeployStatus.Refused, outcome.Status);

        var disallowed = AllowedReferences.Disallowed(host.Compiler.Compile(source).Assembly).ToList();
        Assert.True(disallowed.Any(d => d.Contains(named, StringComparison.Ordinal)), $"{named} not in: {string.Join(" | ", disallowed)}");
        var diagnostic = Assert.Single(outcome.Diagnostics, d => d.Id == "DB0045");
        Assert.Equal(Key, diagnostic.File);
        Assert.Empty(await host.List(Brain("ba"), Ct));
    }
}
