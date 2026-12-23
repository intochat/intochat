using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using IntoChat.Modules.Apps;
using IntoChat.Sandbox.Wire;

namespace IntoChat.Sandbox.Compiler;

internal sealed class SandboxRuleExecutor(SandboxScriptCompiler? compiler = null) : IDisposable
{
    public const int MaxAllowedLines = 30;
    public const int MaxAssemblyBytes = 64 * 1024;
    private const int MaxCachedRules = 512;

    private delegate (bool Abstained, object? Value, string? ResponseText, (string Tool, string ArgsJson)[] Calls) CompiledRuleDelegate(
        IReadOnlyDictionary<string, string> ctx,
        long seed,
        string utterance,
        IReadOnlyDictionary<string, float> frontier);

    private readonly SandboxScriptCompiler _compiler = compiler ?? SandboxScriptCompiler.Shared;
    private readonly ConcurrentDictionary<string, CachedRule> _cache = new(StringComparer.Ordinal);

    public async Task<EvaluateRuleWireResponse> EvaluateAsync(EvaluateRuleWireRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (ValidateRequest(request) is { } validationError)
        {
            return validationError;
        }

        var wrappedSource = FractalRuleHarnessSource.Wrap(request.CSharpExpressionSource!);
        var sourceSha = AppPackageCompiler.ComputeSha256(wrappedSource);
        var (cached, compileFailure) = GetOrCompileRule(request.RuleId!, wrappedSource, sourceSha);
        if (compileFailure is not null || cached is null)
        {
            return compileFailure!;
        }

        cached.Touch();
        return await ExecuteRuleAsync(cached, request, ct).ConfigureAwait(false);
    }

    public void Dispose()
    {
        foreach (var key in _cache.Keys.ToArray())
        {
            if (_cache.TryRemove(key, out var item))
            {
                item.LoadContext.Unload();
            }
        }
    }

    private static EvaluateRuleWireResponse? ValidateRequest(EvaluateRuleWireRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.RuleId))
        {
            return Fail(string.Empty, "RuleId is required.");
        }

        if (string.IsNullOrWhiteSpace(request.CSharpExpressionSource))
        {
            return Fail(string.Empty, "RuleExpression C# source cannot be empty.");
        }

        var nonEmptyLines = request.CSharpExpressionSource.Split('\n').Select(static l => l.Trim())
            .Count(static l => l.Length > 0 && !l.StartsWith("//", StringComparison.Ordinal));
        return nonEmptyLines > MaxAllowedLines
            ? Fail(string.Empty, $"Fractal RuleExpression '{request.RuleId}' has {nonEmptyLines} LOC, exceeding {MaxAllowedLines} LOC maximum.")
            : null;
    }

    private (CachedRule? Cached, EvaluateRuleWireResponse? Failure) GetOrCompileRule(string ruleId, string wrappedSource, string sourceSha)
    {
        if (_cache.TryGetValue(sourceSha, out var cached))
        {
            return (cached, null);
        }

        var compileResp = _compiler.Compile(new CompileScriptWireRequest($"fractal-rule/{ruleId}", [new SourceFileEntry("Rule.cs", wrappedSource)], false));
        if (!compileResp.Succeeded || string.IsNullOrWhiteSpace(compileResp.AssemblyBase64))
        {
            var err = compileResp.Errors.Length > 0 ? compileResp.Errors : ["RuleExpression compilation failed."];
            return (null, new EvaluateRuleWireResponse(false, true, compileResp.Sha256, null, null, [], 0, 0, err));
        }

        var bytes = Convert.FromBase64String(compileResp.AssemblyBase64);
        if (bytes.Length > MaxAssemblyBytes)
        {
            return (null, Fail(compileResp.Sha256, $"Compiled RuleExpression PE size {bytes.Length} B exceeds {MaxAssemblyBytes} B ceiling."));
        }

        return LoadRuleIntoCache(ruleId, sourceSha, compileResp.Sha256, bytes);
    }

    private (CachedRule? Cached, EvaluateRuleWireResponse? Failure) LoadRuleIntoCache(string ruleId, string sourceSha, string compiledSha, byte[] bytes)
    {
        EvictIfOverCapacity();
        var alc = new AppLoadContext($"rule:{ruleId}:{sourceSha[..12]}");
        try
        {
            using var ms = new MemoryStream(bytes, writable: false);
            var asm = alc.LoadFromStream(ms);
            var evalMethod = asm.GetType("FractalRuleHarness", true)!.GetMethod("Invoke", BindingFlags.Public | BindingFlags.Static)
                ?? throw new InvalidOperationException("Compiled rule harness missing Invoke entrypoint.");
            var cached = new CachedRule(compiledSha, alc, evalMethod.CreateDelegate<CompiledRuleDelegate>());
            if (_cache.TryAdd(sourceSha, cached))
            {
                return (cached, null);
            }

            alc.Unload();
            return (_cache[sourceSha], null);
        }
        catch (Exception ex) when (ex is BadImageFormatException or FileLoadException or IOException or InvalidOperationException or TypeLoadException or MissingMethodException)
        {
            alc.Unload();
            return (null, Fail(compiledSha, $"Rule load failure: {ex.Message}"));
        }
    }

    private static async Task<EvaluateRuleWireResponse> ExecuteRuleAsync(CachedRule cached, EvaluateRuleWireRequest request, CancellationToken ct)
    {
        var timeoutMs = Math.Clamp(request.TimeoutMs <= 0 ? 50 : request.TimeoutMs, 2, 1000);
        var maxAlloc = request.MaxAllocatedBytes <= 0 ? 262_144L : request.MaxAllocatedBytes;
        var sw = Stopwatch.StartNew();
        try
        {
            var (outcome, allocated) = await RunWithQuotaAsync(cached, request, timeoutMs, ct).ConfigureAwait(false);
            sw.Stop();
            var us = (long)(sw.Elapsed.TotalMilliseconds * 1000.0);
            if (allocated > maxAlloc)
            {
                return FailMetrics(cached.Sha256, us, allocated, $"RuleExpression exceeded allocation budget ({allocated} B > {maxAlloc} B).");
            }

            var planned = outcome.Calls.Select(static c => new PlannedRuleCapabilityWire(c.Tool, c.ArgsJson)).ToArray();
            return new EvaluateRuleWireResponse(true, outcome.Abstained, cached.Sha256, SerializePrimitiveOrJson(outcome.Value), outcome.ResponseText, planned, Math.Max(1L, us), allocated, []);
        }
        catch (TimeoutException)
        {
            return FailMetrics(cached.Sha256, (long)(sw.Elapsed.TotalMilliseconds * 1000.0), 0, $"RuleExpression timed out after {timeoutMs} ms quota.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var msg = ex is TargetInvocationException { InnerException: { } inner } ? inner.Message : ex.Message;
            return FailMetrics(cached.Sha256, (long)(sw.Elapsed.TotalMilliseconds * 1000.0), 0, msg);
        }
    }

    private static Task<((bool Abstained, object? Value, string? ResponseText, (string Tool, string ArgsJson)[] Calls) Outcome, long Alloc)> RunWithQuotaAsync(
        CachedRule cached,
        EvaluateRuleWireRequest request,
        int timeoutMs,
        CancellationToken ct)
        => Task.Run(() =>
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            var outcome = cached.Delegate(request.ContextBindings ?? [], request.Seed, request.Utterance ?? string.Empty, request.ActiveFrontier ?? []);
            return (Outcome: outcome, Alloc: Math.Max(0L, GC.GetAllocatedBytesForCurrentThread() - before));
        }, ct).WaitAsync(TimeSpan.FromMilliseconds(timeoutMs), ct);

    private void EvictIfOverCapacity()
    {
        if (_cache.Count < MaxCachedRules)
        {
            return;
        }

        var oldest = _cache.OrderBy(static kv => kv.Value.LastAccessTicks).FirstOrDefault();
        if (!string.IsNullOrEmpty(oldest.Key) && _cache.TryRemove(oldest.Key, out var evicted))
        {
            evicted.LoadContext.Unload();
        }
    }

    private static EvaluateRuleWireResponse Fail(string sha, string error)
        => new(false, true, sha, null, null, [], 0, 0, [error]);

    private static EvaluateRuleWireResponse FailMetrics(string sha, long us, long alloc, string error)
        => new(false, true, sha, null, null, [], us, alloc, [error]);

    private static string? SerializePrimitiveOrJson(object? value) => value switch
    {
        null => null,
        string s => JsonSerializer.Serialize(s, IntoChatClient.JsonOptions),
        bool b => b ? "true" : "false",
        int i => i.ToString(CultureInfo.InvariantCulture),
        long l => l.ToString(CultureInfo.InvariantCulture),
        float f => f.ToString("R", CultureInfo.InvariantCulture),
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        decimal m => m.ToString(CultureInfo.InvariantCulture),
        _ => JsonSerializer.Serialize(value.ToString() ?? string.Empty, IntoChatClient.JsonOptions),
    };

    private sealed class CachedRule(string sha256, AppLoadContext loadContext, CompiledRuleDelegate del)
    {
        private long _lastAccessTicks = Stopwatch.GetTimestamp();

        public string Sha256 { get; } = sha256;
        public AppLoadContext LoadContext { get; } = loadContext;
        public CompiledRuleDelegate Delegate { get; } = del;
        public long LastAccessTicks => Volatile.Read(ref _lastAccessTicks);

        public void Touch() => Volatile.Write(ref _lastAccessTicks, Stopwatch.GetTimestamp());
    }
}
