using IntoChat.Testing;
using IntoChat.Host.Kernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.Apps.Tests.Unit.Apps;

public sealed class AppRestoreFacts
{
    private sealed class StubHostedAppTypes(params string[] hostedNames) : IHostedAppTypes
    {
        private readonly HashSet<string> _hosted = new(hostedNames, StringComparer.Ordinal);
        public bool IsHostLoaded(string appKey) => _hosted.Contains(appKey);
    }

    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add((logLevel, formatter(state, exception), exception));
    }

    // The unit host has no program runtime, so every deploy throws: the restore after activation fails, and the first caller of
    // the reactivated app still gets its answer, with the failure on the activity.
    [Fact]
    public async Task RestoreFailureNeverSurfacesToTheFirstCaller()
    {
        using var person = IntoChat.Tests.TestEdge.Authority.Enter(IntoChat.Tests.TestEdge.Authority.Person("owner", "owner", new BrainId("owner")));
        var services = new ServiceCollection();
        services.AddOptions<AppsOptions>();
        services.AddSingleton(TimeProvider.System);
        await using var os = TestHost.Local(o => o.Services = services.BuildServiceProvider()).Register<AppNeuron>();
        var id = new NeuronId(new BrainId("owner"), IntoChat.Host.Primitives.AppGrainType.Name, IntoChat.Host.Primitives.AppRef.Of(new BrainId("owner"), "notes").Key);
        var app = os.Get<IApp>(id);
        var bundle = new SoftwareAppPackage("notes", "1.0.0", new SoftwareScreenSpec("Notes", "Keep notes", [], [], []), "spec", [], "Missing.Notes, Missing");
        try { await app.Import(bundle); }
        catch (InvalidOperationException) { /* the first deploy fails here too; the record is what the reactivation restores */ }

        await os.Deactivate(id);
        var read = await app.Read();

        Assert.Equal("Notes", read.Manifest.Title);
        // The restore is a one-way turn of its own: it lands after the first call, not inside it.
        var after = await AsyncWait.ForValueAsync(
            () => app.Read(),
            snap => snap.Activity.Any(line => line.StartsWith("restore failed:", StringComparison.Ordinal)),
            TimeSpan.FromSeconds(5),
            beforeCheck: () => os.Idle(),
            ct: TestContext.Current.CancellationToken);
        Assert.Contains(after.Activity, line => line.StartsWith("restore failed:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RetiredUneditedOsShippedApp_RestoresCleanlyWithoutError()
    {
        using var person = IntoChat.Tests.TestEdge.Authority.Enter(IntoChat.Tests.TestEdge.Authority.Person("owner", "owner", new BrainId("owner")));
        var logger = new RecordingLogger<AppNeuron>();
        var services = new ServiceCollection();
        services.AddOptions<AppsOptions>();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IHostedAppTypes>(new StubHostedAppTypes("ino", "settings"));
        services.AddSingleton<ILogger<AppNeuron>>(logger);
        await using var os = TestHost.Local(o => o.Services = services.BuildServiceProvider()).Register<AppNeuron>();

        var id = new NeuronId(new BrainId("owner"), IntoChat.Host.Primitives.AppGrainType.Name, IntoChat.Host.Primitives.AppRef.Of(new BrainId("owner"), "uikit").Key);
        var app = os.Get<IApp>(id);
        var bundle = new SoftwareAppPackage("uikit", "1.0.0", new SoftwareScreenSpec("UI Kit", "Retired UI Kit", [], [], []), "spec", [], "IntoChat.Apps.UiKit.UiKitApp, IntoChat.Apps");
        var origin = new AppOrigin(BuiltInSoftware.Publisher, new AppSource.Shipped(), "uikit", "1.0.0");
        try { await app.Import(bundle, origin); }
        catch (InvalidOperationException) { /* persisted state before retirement */ }

        logger.Entries.Clear();
        await os.Deactivate(id);
        var read = await app.Read();
        await AsyncWait.EventuallyAsync(
            () => logger.Entries.Any(e => e.Level == LogLevel.Information && e.Message.Contains("retired shipped app", StringComparison.OrdinalIgnoreCase)),
            TimeSpan.FromSeconds(5),
            beforeCheck: () => os.Idle(),
            ct: TestContext.Current.CancellationToken);
        var after = await app.Read();

        Assert.Equal("UI Kit", read.Manifest.Title);
        Assert.DoesNotContain(after.Activity, line => line.StartsWith("restore failed:", StringComparison.Ordinal));
        Assert.DoesNotContain(logger.Entries, e => e.Level >= LogLevel.Error);
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Information && e.Message.Contains("retired shipped app", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ActiveShippedRootOrEditedOsApp_WithMissingType_StillFailsRestoreLoudly()
    {
        IntoChat.Invocation.RuntimeProtocol.Register(CatalogContractsJson.Default);
        using var person = IntoChat.Tests.TestEdge.Authority.Enter(IntoChat.Tests.TestEdge.Authority.Person("owner", "owner", new BrainId("owner")));
        var logger = new RecordingLogger<AppNeuron>();
        var services = new ServiceCollection();
        services.AddOptions<AppsOptions>();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IHostedAppTypes>(new StubHostedAppTypes("settings"));
        services.AddSingleton<ILogger<AppNeuron>>(logger);
        await using var os = TestHost.Local(o => o.Services = services.BuildServiceProvider()).Register<AppNeuron>();

        // 1. Active shipped root app ("ino") with missing compiled type must still fail restore loudly.
        var rootId = new NeuronId(new BrainId("owner"), IntoChat.Host.Primitives.AppGrainType.Name, IntoChat.Host.Primitives.AppRef.Of(new BrainId("owner"), BuiltInSoftware.Ino).Key);
        var rootApp = os.Get<IApp>(rootId);
        var rootBundle = new SoftwareAppPackage(BuiltInSoftware.Ino, "1.0.0", new SoftwareScreenSpec("Ino", "Root agent", [], [], []), "spec", [], "Missing.InoApp, Missing");
        var rootOrigin = new AppOrigin(BuiltInSoftware.Publisher, new AppSource.Shipped(), BuiltInSoftware.Ino, "1.0.0");
        try { await rootApp.Import(rootBundle, rootOrigin); }
        catch (InvalidOperationException) { /* persisted state */ }

        logger.Entries.Clear();
        await os.Deactivate(rootId);
        _ = await rootApp.Read();

        var afterRoot = await AsyncWait.ForValueAsync(
            () => rootApp.Read(),
            snap => snap.Activity.Any(line => line.StartsWith("restore failed:", StringComparison.Ordinal)),
            TimeSpan.FromSeconds(5),
            beforeCheck: () => os.Idle(),
            ct: TestContext.Current.CancellationToken);
        Assert.Contains(afterRoot.Activity, line => line.StartsWith("restore failed:", StringComparison.Ordinal));
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Error);

        // 2. User-edited os-origin app with missing compiled type must still fail restore loudly.
        var editedId = new NeuronId(new BrainId("owner"), IntoChat.Host.Primitives.AppGrainType.Name, IntoChat.Host.Primitives.AppRef.Of(new BrainId("owner"), "uikit").Key);
        var editedApp = os.Get<IApp>(editedId);
        var editedBundle = new SoftwareAppPackage("uikit", "1.0.0", new SoftwareScreenSpec("UI Kit", "Edited copy", [], [], []), "spec", [], "IntoChat.Apps.UiKit.UiKitApp, IntoChat.Apps");
        var editedOrigin = new AppOrigin(BuiltInSoftware.Publisher, new AppSource.Shipped(), "uikit", "1.0.0");
        try { await editedApp.Import(editedBundle, editedOrigin); }
        catch (InvalidOperationException) { /* persisted state */ }
        try { await editedApp.Rollback("1.0.0"); }
        catch (InvalidOperationException) { /* rollback marks Edited = true before Deploy() throws */ }

        logger.Entries.Clear();
        await os.Deactivate(editedId);
        _ = await editedApp.Read();

        var afterEdited = await AsyncWait.ForValueAsync(
            () => editedApp.Read(),
            snap => snap.Activity.Any(line => line.StartsWith("restore failed:", StringComparison.Ordinal)),
            TimeSpan.FromSeconds(5),
            beforeCheck: () => os.Idle(),
            ct: TestContext.Current.CancellationToken);
        Assert.Contains(afterEdited.Activity, line => line.StartsWith("restore failed:", StringComparison.Ordinal));
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Error);
    }
}
