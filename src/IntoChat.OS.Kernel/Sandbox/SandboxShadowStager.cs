using System.Security.Cryptography;

namespace IntoChat.OS.Kernel.Sandbox;

internal static class SandboxShadowStager
{
    public static string ResolveAssemblyPath(string? configuredPath)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            return File.Exists(configuredPath)
                ? Path.GetFullPath(configuredPath)
                : throw new FileNotFoundException($"Configured UnitHostAssemblyPath '{configuredPath}' was not found.", configuredPath);
        }

        var baseDir = AppContext.BaseDirectory;
        return TryResolveRelativeSandbox(baseDir)
            ?? TryResolveBuildTreeSandbox(baseDir)
            ?? throw new FileNotFoundException($"Could not locate IntoChat.OS.Sandbox.dll with a valid .runtimeconfig.json starting from '{baseDir}'.");
    }

    private static string? TryResolveRelativeSandbox(string baseDir)
    {
        var nativeBinaryName = OperatingSystem.IsWindows() ? "IntoChat.OS.Sandbox.exe" : "IntoChat.OS.Sandbox";
        string[] nativeCandidates =
        [
            Path.Combine(baseDir, nativeBinaryName), Path.Combine(baseDir, "unithost", nativeBinaryName),
            Path.Combine(baseDir, "..", "unithost", nativeBinaryName), Path.Combine(baseDir, "sandbox", nativeBinaryName),
            Path.Combine(baseDir, "..", "sandbox", nativeBinaryName),
        ];
        if (nativeCandidates.FirstOrDefault(File.Exists) is { } nativeHit) { return Path.GetFullPath(nativeHit); }

        string[] dllCandidates =
        [
            Path.Combine(baseDir, "IntoChat.OS.Sandbox.dll"), Path.Combine(baseDir, "unithost", "IntoChat.OS.Sandbox.dll"),
            Path.Combine(baseDir, "..", "unithost", "IntoChat.OS.Sandbox.dll"), Path.Combine(baseDir, "sandbox", "IntoChat.OS.Sandbox.dll"),
            Path.Combine(baseDir, "..", "sandbox", "IntoChat.OS.Sandbox.dll"),
        ];
        return dllCandidates.FirstOrDefault(HasValidRuntimeConfig) is { } dllHit ? Path.GetFullPath(dllHit) : null;
    }

    private static string? TryResolveBuildTreeSandbox(string baseDir)
    {
        var current = new DirectoryInfo(baseDir);
        for (var depth = 0; depth < 8 && current is not null; depth++, current = current.Parent)
        {
            string[] candidates =
            [
                Path.Combine(current.FullName, "artifacts", "bin", "IntoChat.OS.Sandbox", "release", "IntoChat.OS.Sandbox.dll"),
                Path.Combine(current.FullName, "artifacts", "bin", "IntoChat.OS.Sandbox", "debug", "IntoChat.OS.Sandbox.dll"),
                Path.Combine(current.FullName, "src", "IntoChat.OS.Sandbox", "bin", "Release", "net11.0", "IntoChat.OS.Sandbox.dll"),
                Path.Combine(current.FullName, "src", "IntoChat.OS.Sandbox", "bin", "Debug", "net11.0", "IntoChat.OS.Sandbox.dll"),
            ];
            if (candidates.FirstOrDefault(HasValidRuntimeConfig) is { } hit) { return hit; }
        }

        return null;
    }

    public static string StageShadowAssembly(string assemblyPath, string? shadowRoot = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(assemblyPath);
        var fullAssemblyPath = Path.GetFullPath(assemblyPath);
        var sourceDir = Path.GetDirectoryName(fullAssemblyPath);
        if (string.IsNullOrWhiteSpace(sourceDir) || !Directory.Exists(sourceDir) || !File.Exists(fullAssemblyPath)) { return fullAssemblyPath; }
        var info = new FileInfo(fullAssemblyPath);
        var fingerprint = Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{info.Name}|{info.Length}|{info.LastWriteTimeUtc.Ticks}")))[..12];
        var root = string.IsNullOrWhiteSpace(shadowRoot) ? Path.Combine(Path.GetTempPath(), "intochat-sandbox", "shadow") : Path.GetFullPath(shadowRoot);
        var targetDir = Path.Combine(root, "rev-" + fingerprint);
        var targetAssemblyPath = Path.Combine(targetDir, info.Name);
        if (!File.Exists(targetAssemblyPath)) { CopyDirectoryForShadow(sourceDir, targetDir); }
        return File.Exists(targetAssemblyPath) ? targetAssemblyPath : fullAssemblyPath;
    }

    private static void CopyDirectoryForShadow(string sourceDir, string targetDir)
    {
        _ = Directory.CreateDirectory(targetDir);
        foreach (var file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.TopDirectoryOnly))
        {
            var dest = Path.Combine(targetDir, Path.GetFileName(file));
            if (File.Exists(dest)) { continue; }
            try { File.Copy(file, dest, overwrite: false); }
            catch (IOException ex) when (File.Exists(dest)) { _ = ex; }
        }

        foreach (var subDir in Directory.EnumerateDirectories(sourceDir, "*", SearchOption.TopDirectoryOnly))
        {
            CopyDirectoryForShadow(subDir, Path.Combine(targetDir, Path.GetFileName(subDir)));
        }
    }

    private static bool HasValidRuntimeConfig(string dllPath)
        => File.Exists(dllPath) && File.Exists(Path.ChangeExtension(dllPath, ".runtimeconfig.json"));
}
