using System.Runtime.InteropServices;
using IntoChat.Kernel.Sandbox;
using IntoChat.Sandbox;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Wire;
using Microsoft.AspNetCore.Http;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Tests.Unit.Sandbox;

public sealed class SandboxEscapeHardeningFacts
{
    [Theory]
    [InlineData("public static class Evil { public static string Run() => System.Environment.MachineName; }")]
    [InlineData("public static class Evil { public static string? Run() => System.Environment.GetEnvironmentVariable(\"PATH\"); }")]
    [InlineData("using static System.Environment; public static class Evil { public static string Run() => MachineName; }")]
    [InlineData("public static class Evil { public static object Run() => typeof(System.Environment); }")]
    [InlineData("public static class Evil { public static object? Run() => System.Type.GetType(\"System.IO.File\"); }")]
    [InlineData("using System; public static class Evil { public static Func<string, Type?> Run() => Type.GetType; }")]
    [InlineData("public static class Evil { public static object? Run() => typeof(string).GetMethod(\"Concat\"); }")]
    [InlineData("public static class Evil { public static object? Run() => System.Activator.CreateInstance(typeof(object)); }")]
    [InlineData("public static class Evil { public static object Run() => System.Activator.CreateInstance<object>(); }")]
    [InlineData("public static class Evil { public static object? Run() => typeof(string).GetMethod(\"Concat\")!.Invoke(null, new object[] { \"a\", \"b\" }); }")]
    [InlineData("using System.Reflection; public static class Evil { public static object? Run(MethodInfo m) => m.Invoke(null, null); }")]
    [InlineData("public static class Evil { public static int Run() => System.Runtime.CompilerServices.Unsafe.SizeOf<int>(); }")]
    [InlineData("public static class Evil { public static string Run() => System.IO.File.ReadAllText(\"/etc/passwd\"); }")]
    [InlineData("public static class Evil { public static object Run() { dynamic x = 1; return x; } }")]
    public void BehaviorScriptSemanticInspectorRejectsReflectionEnvironmentAndEscapeVectors(string source)
    {
        var compilation = CreateRawCompilation("SemanticEscapeProbe", source);
        var result = BehaviorScriptSemanticInspector.Inspect(compilation);

        Assert.NotEmpty(result.Errors);
    }

    [Theory]
    [InlineData("public static class Evil { public static string Run() => System.Environment.MachineName; }")]
    [InlineData("public static class Evil { public static string? Run() => System.Environment.GetEnvironmentVariable(\"PATH\"); }")]
    [InlineData("public static class Evil { public static object? Run() => System.Type.GetType(\"System.IO.File\"); }")]
    [InlineData("public static class Evil { public static object? Run() => System.Activator.CreateInstance(typeof(object)); }")]
    [InlineData("public static class Evil { public static object? Run() => typeof(string).GetMethod(\"Concat\")!.Invoke(null, new object[] { \"a\", \"b\" }); }")]
    [InlineData("public static class Evil { public static int Run() => System.Runtime.CompilerServices.Unsafe.SizeOf<int>(); }")]
    public void PeAssemblyVerifierIndependentlyRejectsReflectionAndEnvironmentReferences(string source)
    {
        // Compile directly via Roslyn without BehaviorScriptSemanticInspector to prove PE verification alone blocks escapes.
        var peBytes = EmitRawPeBytes("PeEscapeProbe", source);
        var errors = PeAssemblyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(peBytes);

        Assert.NotEmpty(errors);
    }

    [Theory]
    [InlineData("System.Environment.MachineName")]
    [InlineData("System.Environment.GetEnvironmentVariable(\"PATH\")")]
    [InlineData("System.Type.GetType(\"System.IO.File\")")]
    [InlineData("System.Activator.CreateInstance(typeof(object))")]
    [InlineData("typeof(string).GetMethod(\"Concat\")!.Invoke(null, new object[] { \"a\", \"b\" })")]
    public void EvaluateRuleRejectsEnvironmentReflectionAndActivatorExpressions(string expression)
    {
        var compiler = new SandboxScriptCompiler();
        var response = compiler.EvaluateRule(new EvaluateRuleWireRequest(
            RuleId: "escape-rule",
            CSharpExpressionSource: expression,
            Seed: 0,
            ContextBindings: new Dictionary<string, string> { ["env"] = "prod" },
            Utterance: "hello",
            MaxAllocatedBytes: 1024 * 1024));

        Assert.False(response.Succeeded);
        Assert.True(response.Abstained);
        Assert.NotEmpty(response.Errors);
    }

    [Fact]
    public void EvaluateRuleAdmitsAndExecutesLegitimateExpressions()
    {
        var compiler = new SandboxScriptCompiler();
        var response = compiler.EvaluateRule(new EvaluateRuleWireRequest(
            RuleId: "safe-rule",
            CSharpExpressionSource: "ctx.TryGetValue(\"env\", out var env) && env == \"prod\" && utterance != null && utterance.Contains(\"deploy\", StringComparison.OrdinalIgnoreCase)",
            Seed: 0,
            ContextBindings: new Dictionary<string, string> { ["env"] = "prod" },
            Utterance: "Please deploy now",
            MaxAllocatedBytes: 1024 * 1024));

        Assert.True(response.Succeeded, string.Join("; ", response.Errors));
        Assert.False(response.Abstained);
        Assert.Equal("True", response.ResponseText);
        Assert.Empty(response.Errors);
    }

    [Fact]
    public void CompileAndPeVerifierAdmitLegitimateSdkCollectionsLinqJsonAndAsyncScripts()
    {
        var compiler = new SandboxScriptCompiler();
        const string source = """
            using System;
            using System.Collections.Generic;
            using System.Linq;
            using System.Text.Json;
            using System.Threading;
            using System.Threading.Tasks;
            using DigitalBrain;

            public sealed class LegitimateBehavior
            {
                public sealed record Payload(string Name, int Count);

                public async Task<string> ExecuteAsync(IBrain brain, CancellationToken ct)
                {
                    var items = new List<int> { 3, 1, 2 };
                    var sorted = items.Where(static x => x > 0).OrderBy(static x => x).ToArray();
                    var typeName = typeof(Payload).FullName ?? nameof(Payload);
                    await Task.CompletedTask;
                    return JsonSerializer.Serialize(new Payload(typeName, sorted.Length));
                }
            }
            """;

        var compiled = compiler.Compile(new CompileScriptWireRequest(
            ScriptId: "user/legitimate-behavior",
            Files: [new SourceFileEntry("LegitimateBehavior.cs", source)],
            IsPackage: false));

        Assert.True(compiled.Succeeded, string.Join("; ", compiled.Errors));
        Assert.Empty(compiled.Errors);
        Assert.False(string.IsNullOrEmpty(compiled.AssemblyBase64));

        var peBytes = Convert.FromBase64String(compiled.AssemblyBase64!);
        var peErrors = PeAssemblyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(peBytes);
        Assert.Empty(peErrors);
    }

    [Fact]
    public void VerifySkillRejectsMaliciousEnvironmentAccess()
    {
        var compiler = new SandboxScriptCompiler();
        const string source = """
            public sealed class MaliciousSkill
            {
                public static void VerifyScenario(string scenarioName)
                {
                    _ = System.Environment.MachineName;
                }
            }
            """;

        var response = compiler.VerifySkill(new VerifySkillWireRequest(
            ScriptId: "user/evil-skill",
            CSharpSource: source,
            FeatureText: "Feature: Evil\n  Scenario: Exfiltrate\n    Given anything"));

        Assert.False(response.Passed);
        Assert.Equal(1, response.FailedCount);
    }

    [Fact]
    public void LocalSandboxProcessHostLinuxUsesBwrapScrubsHostSecretsAndUsesStdinEnrollKey()
    {
        var hostEnv = new Dictionary<string, string?>
        {
            ["AWS_SECRET_ACCESS_KEY"] = "super-secret-aws-key",
            ["DATABASE_URL"] = "postgres://admin:secret@db/prod",
            ["IntoChatOS__Sandbox__EnrollKey"] = "leaked-host-key",
            ["DOTNET_ROOT"] = "/opt/dotnet",
        };
        var options = new SandboxOptions { RequireOsIsolation = true };

        var psi = LocalSandboxProcessHost.BuildWorkerStartInfo(
            sandboxDllPath: "/srv/sandbox/IntoChat.OS.Sandbox.dll",
            workerUrl: "http://127.0.0.1:41234",
            options: options,
            platformOverride: OSPlatform.Linux,
            fileExists: static path => path is "/usr/bin/bwrap" or "/opt/dotnet/dotnet",
            hostEnvironment: hostEnv);

        Assert.Equal("/usr/bin/bwrap", psi.FileName);
        Assert.True(psi.RedirectStandardInput);
        Assert.Contains("--clearenv", psi.ArgumentList);
        Assert.Contains("--unshare-pid", psi.ArgumentList);
        Assert.Contains("--unshare-ipc", psi.ArgumentList);
        Assert.Contains("--unshare-uts", psi.ArgumentList);
        Assert.Contains("--die-with-parent", psi.ArgumentList);
        Assert.Contains("--tmpfs", psi.ArgumentList);
        Assert.Contains(LocalSandboxProcessHost.EnrollKeyStdinArg, psi.ArgumentList);

        // Host secrets and enrollment key must never appear in child environment or bwrap arguments.
        Assert.False(psi.Environment.ContainsKey("AWS_SECRET_ACCESS_KEY"));
        Assert.False(psi.Environment.ContainsKey("DATABASE_URL"));
        Assert.False(psi.Environment.ContainsKey("IntoChatOS__Sandbox__EnrollKey"));
        Assert.False(psi.Environment.ContainsKey("INTOCHAT_SANDBOX_ENROLL_KEY"));
        Assert.Equal("http://127.0.0.1:41234", psi.Environment["ASPNETCORE_URLS"]);
        Assert.Equal("0", psi.Environment["DOTNET_EnableDiagnostics"]);
        Assert.DoesNotContain(psi.ArgumentList, static a => a.Contains("AWS_SECRET_ACCESS_KEY", StringComparison.Ordinal));
        Assert.DoesNotContain(psi.ArgumentList, static a => a.Contains("super-secret-aws-key", StringComparison.Ordinal));
        Assert.DoesNotContain(psi.ArgumentList, static a => a.Contains("EnrollKey", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void LocalSandboxProcessHostFailsClosedWhenOsIsolationIsRequiredAndUnavailable()
    {
        var options = new SandboxOptions { RequireOsIsolation = true };

        var linuxEx = Assert.Throws<InvalidOperationException>(() =>
            LocalSandboxProcessHost.BuildWorkerStartInfo(
                sandboxDllPath: "/srv/sandbox/IntoChat.OS.Sandbox.dll",
                workerUrl: "http://127.0.0.1:41234",
                options: options,
                platformOverride: OSPlatform.Linux,
                fileExists: static _ => false));
        Assert.Contains("bwrap", linuxEx.Message, StringComparison.OrdinalIgnoreCase);

        var macEx = Assert.Throws<InvalidOperationException>(() =>
            LocalSandboxProcessHost.BuildWorkerStartInfo(
                sandboxDllPath: "/srv/sandbox/IntoChat.OS.Sandbox.dll",
                workerUrl: "http://127.0.0.1:41234",
                options: options,
                platformOverride: OSPlatform.OSX,
                fileExists: static _ => false));
        Assert.Contains("sandbox-exec", macEx.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LocalSandboxProcessHostAllowsFallbackWhenRequireOsIsolationIsFalse()
    {
        var options = new SandboxOptions { RequireOsIsolation = false };

        var psi = LocalSandboxProcessHost.BuildWorkerStartInfo(
            sandboxDllPath: "/srv/sandbox/IntoChat.OS.Sandbox.dll",
            workerUrl: "http://127.0.0.1:41234",
            options: options,
            platformOverride: OSPlatform.Linux,
            fileExists: static path => path == "/usr/bin/dotnet",
            hostEnvironment: new Dictionary<string, string?> { ["SECRET_TOKEN"] = "do-not-leak" });

        Assert.Equal("/usr/bin/dotnet", psi.FileName);
        Assert.Contains(LocalSandboxProcessHost.EnrollKeyStdinArg, psi.ArgumentList);
        Assert.True(psi.RedirectStandardInput);
        Assert.False(psi.Environment.ContainsKey("SECRET_TOKEN"));
        Assert.False(psi.Environment.ContainsKey("IntoChatOS__Sandbox__EnrollKey"));
    }

    [Fact]
    public void LocalSandboxProcessHostMacOsUsesRestrictiveSandboxExecProfile()
    {
        var options = new SandboxOptions { RequireOsIsolation = true };

        var psi = LocalSandboxProcessHost.BuildWorkerStartInfo(
            sandboxDllPath: "/srv/sandbox/IntoChat.OS.Sandbox.dll",
            workerUrl: "http://127.0.0.1:41234",
            options: options,
            platformOverride: OSPlatform.OSX,
            fileExists: static path => path is "/usr/bin/sandbox-exec" or "/usr/local/bin/dotnet",
            hostEnvironment: new Dictionary<string, string?> { ["SECRET_TOKEN"] = "do-not-leak" });

        Assert.Equal("/usr/bin/sandbox-exec", psi.FileName);
        Assert.Equal("-p", psi.ArgumentList[0]);
        Assert.Contains("(deny default)", psi.ArgumentList[1], StringComparison.Ordinal);
        Assert.Contains(LocalSandboxProcessHost.EnrollKeyStdinArg, psi.ArgumentList);
        Assert.False(psi.Environment.ContainsKey("SECRET_TOKEN"));
    }

    [Fact]
    public void KernelUrlPolicyAuthenticatesUsingStdinDeliveredEnrollKeyWithoutEnvConfig()
    {
        var emptyConfig = new ConfigurationBuilder().Build();
        var policy = new KernelUrlPolicy(emptyConfig, new SandboxEnrollKey("stdin-delivered-secret-key"));

        var missingHeaderCtx = new DefaultHttpContext();
        Assert.False(policy.ValidateEnrollKey(missingHeaderCtx));

        var wrongHeaderCtx = new DefaultHttpContext();
        wrongHeaderCtx.Request.Headers["X-Sandbox-Enroll-Key"] = "wrong-key";
        Assert.False(policy.ValidateEnrollKey(wrongHeaderCtx));

        var validHeaderCtx = new DefaultHttpContext();
        validHeaderCtx.Request.Headers["X-Sandbox-Enroll-Key"] = "stdin-delivered-secret-key";
        Assert.True(policy.ValidateEnrollKey(validHeaderCtx));
    }

    private static CSharpCompilation CreateRawCompilation(string assemblyName, string source)
    {
        var runtimeDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var refs = new List<MetadataReference>
        {
            MetadataReference.CreateFromFile(Path.Combine(runtimeDir, "System.Private.CoreLib.dll")),
            MetadataReference.CreateFromFile(Path.Combine(runtimeDir, "System.Runtime.dll")),
            MetadataReference.CreateFromFile(Path.Combine(runtimeDir, "System.Collections.dll")),
            MetadataReference.CreateFromFile(Path.Combine(runtimeDir, "System.Linq.dll")),
            MetadataReference.CreateFromFile(Path.Combine(runtimeDir, "System.Text.Json.dll")),
        };

        var tree = CSharpSyntaxTree.ParseText(source, CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview));
        return CSharpCompilation.Create(
            assemblyName,
            [tree],
            refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: false));
    }

    private static byte[] EmitRawPeBytes(string assemblyName, string source)
    {
        var compilation = CreateRawCompilation(assemblyName, source);
        using var ms = new MemoryStream();
        var emit = compilation.Emit(ms);
        Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics.Select(static d => d.ToString())));
        return ms.ToArray();
    }
}
