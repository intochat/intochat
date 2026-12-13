using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Sandbox.Wire;

namespace IntoChat.OS.Sandbox.Compiler;

/// <summary>
/// Out-of-process jailed compiler and LRU collectible <see cref="AppLoadContext"/> delegate executor for
/// 5-15 LOC pure C# fractal <c>RuleExpression</c> nodes inside <c>IntoChat.OS.Sandbox</c> (<c>POST /rules/evaluate</c>).
/// Enforces <see cref="ScriptSafetyPolicy"/> + <see cref="PeMetadataSafetyVerifier"/> (&lt;= 64 KiB PE, zero P/Invoke),
/// hard wall-clock timeout, and per-invocation thread allocation ceiling.
/// </summary>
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
        if (string.IsNullOrWhiteSpace(request.RuleId))
        {
            return Fail(string.Empty, "RuleId is required.");
        }

        if (string.IsNullOrWhiteSpace(request.CSharpExpressionSource))
        {
            return Fail(string.Empty, "RuleExpression C# source cannot be empty.");
        }

        var nonEmptyLines = request.CSharpExpressionSource
            .Split('\n')
            .Select(static l => l.Trim())
            .Count(static l => l.Length > 0 && !l.StartsWith("//", StringComparison.Ordinal));
        if (nonEmptyLines > MaxAllowedLines)
        {
            return Fail(string.Empty, $"Fractal RuleExpression '{request.RuleId}' has {nonEmptyLines} LOC, exceeding {MaxAllowedLines} LOC maximum.");
        }

        var wrappedSource = BuildWrappedRuleSource(request.CSharpExpressionSource);
        var sourceSha = AppPackageCompiler.ComputeSha256(wrappedSource);

        if (!_cache.TryGetValue(sourceSha, out var cached))
        {
            var compileResp = _compiler.Compile(new CompileScriptWireRequest(
                $"fractal-rule/{request.RuleId}",
                [new SourceFileEntry("Rule.cs", wrappedSource)],
                IsPackage: false));

            if (!compileResp.Succeeded || string.IsNullOrWhiteSpace(compileResp.AssemblyBase64))
            {
                return new EvaluateRuleWireResponse(
                    Succeeded: false,
                    Abstained: true,
                    CompiledSha256: compileResp.Sha256,
                    ResultValueJson: null,
                    ResponseText: null,
                    PlannedCalls: [],
                    ElapsedMicroseconds: 0,
                    AllocatedBytes: 0,
                    Errors: compileResp.Errors.Length > 0 ? compileResp.Errors : ["RuleExpression compilation failed."]);
            }

            var assemblyBytes = Convert.FromBase64String(compileResp.AssemblyBase64);
            if (assemblyBytes.Length > MaxAssemblyBytes)
            {
                return Fail(compileResp.Sha256, $"Compiled RuleExpression PE size {assemblyBytes.Length} B exceeds {MaxAssemblyBytes} B ceiling.");
            }

            EvictIfOverCapacity();
            var alc = new AppLoadContext($"rule:{request.RuleId}:{sourceSha[..12]}");
            try
            {
                using var ms = new MemoryStream(assemblyBytes, writable: false);
                var asm = alc.LoadFromStream(ms);
                var hostType = asm.GetType("FractalRuleHarness", throwOnError: true)!;
                var evalMethod = hostType.GetMethod("Invoke", BindingFlags.Public | BindingFlags.Static)
                    ?? throw new InvalidOperationException("Compiled rule harness missing Invoke entrypoint.");
                var del = evalMethod.CreateDelegate<CompiledRuleDelegate>();
                cached = new CachedRule(compileResp.Sha256, alc, del);
                if (!_cache.TryAdd(sourceSha, cached))
                {
                    alc.Unload();
                    cached = _cache[sourceSha];
                }
            }
            catch (Exception ex)
            {
                alc.Unload();
                return Fail(compileResp.Sha256, $"Rule load failure: {ex.Message}");
            }
        }

        cached.Touch();
        var ctxDict = (IReadOnlyDictionary<string, string>)(request.ContextBindings ?? []);
        var utterance = request.Utterance ?? string.Empty;
        var frontier = (IReadOnlyDictionary<string, float>)(request.ActiveFrontier ?? []);
        var timeoutMs = Math.Clamp(request.TimeoutMs <= 0 ? 50 : request.TimeoutMs, 2, 1000);
        var maxAlloc = request.MaxAllocatedBytes <= 0 ? 262_144L : request.MaxAllocatedBytes;

        var sw = Stopwatch.StartNew();
        long allocated = 0;

        try
        {
            var evalTask = Task.Run(() =>
            {
                var beforeBytes = GC.GetAllocatedBytesForCurrentThread();
                var outcome = cached.Delegate(ctxDict, request.Seed, utterance, frontier);
                var afterBytes = GC.GetAllocatedBytesForCurrentThread();
                return (Outcome: outcome, Alloc: Math.Max(0L, afterBytes - beforeBytes));
            }, ct);

            var (outcome, threadAlloc) = await evalTask.WaitAsync(TimeSpan.FromMilliseconds(timeoutMs), ct).ConfigureAwait(false);
            sw.Stop();
            allocated = threadAlloc;

            if (allocated > maxAlloc)
            {
                return new EvaluateRuleWireResponse(
                    Succeeded: false,
                    Abstained: true,
                    CompiledSha256: cached.Sha256,
                    ResultValueJson: null,
                    ResponseText: null,
                    PlannedCalls: [],
                    ElapsedMicroseconds: (long)(sw.Elapsed.TotalMilliseconds * 1000.0),
                    AllocatedBytes: allocated,
                    Errors: [$"RuleExpression exceeded allocation budget ({allocated} B > {maxAlloc} B)."]);
            }

            var planned = outcome.Calls
                .Select(static c => new PlannedRuleCapabilityWire(c.Tool, c.ArgsJson))
                .ToArray();
            var resultJson = SerializePrimitiveOrJson(outcome.Value);

            return new EvaluateRuleWireResponse(
                Succeeded: true,
                Abstained: outcome.Abstained,
                CompiledSha256: cached.Sha256,
                ResultValueJson: resultJson,
                ResponseText: outcome.ResponseText,
                PlannedCalls: planned,
                ElapsedMicroseconds: Math.Max(1L, (long)(sw.Elapsed.TotalMilliseconds * 1000.0)),
                AllocatedBytes: allocated,
                Errors: []);
        }
        catch (TimeoutException)
        {
            sw.Stop();
            return new EvaluateRuleWireResponse(
                Succeeded: false,
                Abstained: true,
                CompiledSha256: cached.Sha256,
                ResultValueJson: null,
                ResponseText: null,
                PlannedCalls: [],
                ElapsedMicroseconds: (long)(sw.Elapsed.TotalMilliseconds * 1000.0),
                AllocatedBytes: allocated,
                Errors: [$"RuleExpression timed out after {timeoutMs} ms quota."]);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sw.Stop();
            var msg = ex is TargetInvocationException { InnerException: { } inner } ? inner.Message : ex.Message;
            return new EvaluateRuleWireResponse(
                Succeeded: false,
                Abstained: true,
                CompiledSha256: cached.Sha256,
                ResultValueJson: null,
                ResponseText: null,
                PlannedCalls: [],
                ElapsedMicroseconds: (long)(sw.Elapsed.TotalMilliseconds * 1000.0),
                AllocatedBytes: allocated,
                Errors: [msg]);
        }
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

    private static string? SerializePrimitiveOrJson(object? value)
    {
        return value switch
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
    }

    private static string BuildWrappedRuleSource(string userExpression)
    {
        // Top-level return makes it a valid ConsoleApplication entry point for AppPackageCompiler,
        // while FractalRuleHarness provides pure deterministic helpers: Abstain(), Call(tool, argsJson, reply), Reply(text).
        return $$"""
            using System;
            using System.Collections.Generic;
            using System.Globalization;
            using System.Linq;
            using System.Text.RegularExpressions;

            return;

            public static class FractalRuleHarness
            {
                public sealed class RuleOutcomeBox
                {
                    public bool Abstained { get; init; }
                    public object? Value { get; init; }
                    public string? ResponseText { get; init; }
                    public (string Tool, string ArgsJson)[] Calls { get; init; } = Array.Empty<(string, string)>();
                }

                public static RuleOutcomeBox Abstain(string? reason = null)
                    => new RuleOutcomeBox { Abstained = true, Value = reason };

                public static RuleOutcomeBox Reply(string responseText, object? value = null)
                    => new RuleOutcomeBox { Abstained = false, Value = value ?? responseText, ResponseText = responseText };

                public static RuleOutcomeBox Call(string toolName, string argumentsJson, string? responseText = null)
                    => new RuleOutcomeBox
                    {
                        Abstained = false,
                        Value = responseText ?? toolName,
                        ResponseText = responseText,
                        Calls = new[] { (toolName, argumentsJson) },
                    };

                public static RuleOutcomeBox CallMany((string Tool, string ArgsJson)[] calls, string? responseText = null)
                    => new RuleOutcomeBox
                    {
                        Abstained = false,
                        Value = responseText,
                        ResponseText = responseText,
                        Calls = calls ?? Array.Empty<(string, string)>(),
                    };

                public static string JsonEscape(string? raw)
                    => (raw ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");

                public static (bool Abstained, object? Value, string? ResponseText, (string Tool, string ArgsJson)[] Calls) Invoke(
                    IReadOnlyDictionary<string, string> ctx,
                    long seed,
                    string utterance,
                    IReadOnlyDictionary<string, float> frontier)
                {
                    var raw = EvaluateCore(ctx, seed, utterance, frontier);
                    if (raw is RuleOutcomeBox box)
                    {
                        return (box.Abstained, box.Value, box.ResponseText, box.Calls);
                    }

                    return (false, raw, raw?.ToString(), Array.Empty<(string, string)>());
                }

                private static object? EvaluateCore(
                    IReadOnlyDictionary<string, string> ctx,
                    long seed,
                    string utterance,
                    IReadOnlyDictionary<string, float> frontier)
                {
                    {{userExpression}}
                }
            }
            """;
    }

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
