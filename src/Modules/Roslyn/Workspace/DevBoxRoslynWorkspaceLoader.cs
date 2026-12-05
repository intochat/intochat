using System.Globalization;
using System.Reflection.PortableExecutable;
using System.Security;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using DigitalBrain.Caching;
using DigitalBrain.Capabilities.Storage.Confinement;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Microsoft.Roslyn;

internal sealed class DevBoxRoslynWorkspaceLoader(ILogger<DevBoxRoslynWorkspaceLoader>? logger = null)
{
    private static readonly CSharpParseOptions ParseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
    private static readonly Lazy<MetadataReference[]> RuntimePlatformReferences = new(LoadRuntimePlatformReferences);
    private readonly BoundedCache<string, MetadataReference> _metadataCache = new(1024, StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> SkippedDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "obj", ".git", ".worktrees", ".vs", ".idea", "node_modules", "artifacts", "TestResults",
    };

    private static readonly string[] CoreDefaultUsings =
    [
        "System",
        "System.Collections.Generic",
        "System.IO",
        "System.Linq",
        "System.Net.Http",
        "System.Threading",
        "System.Threading.Tasks",
    ];

    private static readonly string[] WebDefaultUsings =
    [
        "System.Net.Http.Json",
        "Microsoft.AspNetCore.Builder",
        "Microsoft.AspNetCore.Hosting",
        "Microsoft.AspNetCore.Http",
        "Microsoft.AspNetCore.Routing",
        "Microsoft.Extensions.Configuration",
        "Microsoft.Extensions.DependencyInjection",
        "Microsoft.Extensions.Hosting",
        "Microsoft.Extensions.Logging",
    ];

    internal sealed record LoadedDevBoxSolution(
        AdhocWorkspace Workspace,
        string? EntryPath,
        int LoadedReferencesCount,
        IReadOnlyDictionary<string, string> DocumentRelativePaths) : IDisposable
    {
        public void Dispose() => Workspace.Dispose();
    }

    private sealed record ProjectSpec(
        string Name,
        string FilePath,
        string Directory,
        string Sdk,
        string TargetFramework,
        bool ImplicitUsings,
        bool NullableEnable,
        bool IsExecutable,
        bool HasAspNetFrameworkReference,
        string[] ProjectReferencePaths,
        string[] SourceFiles);

    public async Task<LoadedDevBoxSolution> LoadAsync(string worktreeRoot, CancellationToken ct)
    {
        var normalizedRoot = NormalizeRoot(worktreeRoot);
        var (entryPath, projectFiles) = DiscoverProjects(normalizedRoot);

        var workspace = new AdhocWorkspace();
        try
        {
            if (projectFiles.Count == 0)
            {
                return await LoadLooseCSharpFilesAsync(workspace, normalizedRoot, ct).ConfigureAwait(false);
            }

            var specs = new List<ProjectSpec>(projectFiles.Count);
            foreach (var csproj in projectFiles)
            {
                ct.ThrowIfCancellationRequested();
                specs.Add(ParseProjectSpec(normalizedRoot, csproj));
            }

            var projectIdsByPath = new Dictionary<string, ProjectId>(StringComparer.OrdinalIgnoreCase);
            foreach (var spec in specs)
            {
                projectIdsByPath[spec.FilePath] = ProjectId.CreateNewId(debugName: spec.Name);
            }

            var ordered = TopologicalSort(specs);
            var totalReferences = 0;
            var docRelPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var spec in ordered)
            {
                ct.ThrowIfCancellationRequested();
                var projectId = projectIdsByPath[spec.FilePath];
                var refs = ResolveMetadataReferences(normalizedRoot, spec);
                totalReferences += refs.Count;

                var projRefs = spec.ProjectReferencePaths
                    .Where(projectIdsByPath.ContainsKey)
                    .Select(p => new ProjectReference(projectIdsByPath[p]))
                    .ToArray();

                var outputKind = spec.IsExecutable
                    ? OutputKind.ConsoleApplication
                    : OutputKind.DynamicallyLinkedLibrary;

                var info = ProjectInfo.Create(
                        projectId,
                        VersionStamp.Create(),
                        spec.Name,
                        spec.Name,
                        LanguageNames.CSharp,
                        filePath: spec.FilePath)
                    .WithParseOptions(ParseOptions)
                    .WithCompilationOptions(new CSharpCompilationOptions(
                        outputKind,
                        nullableContextOptions: spec.NullableEnable ? NullableContextOptions.Enable : NullableContextOptions.Disable))
                    .WithMetadataReferences(refs)
                    .WithProjectReferences(projRefs);

                var project = workspace.AddProject(info);

                if (spec.ImplicitUsings)
                {
                    var isWeb = spec.Sdk.Contains("Web", StringComparison.OrdinalIgnoreCase) || spec.HasAspNetFrameworkReference;
                    var globalUsingsText = BuildImplicitUsingsSource(isWeb);
                    var syntheticPath = Path.Combine(spec.Directory, "obj", "__DevBoxImplicitUsings.g.cs");
                    project = project.AddDocument("__DevBoxImplicitUsings.g.cs", globalUsingsText, filePath: syntheticPath).Project;
                }

                foreach (var sourcePath in spec.SourceFiles)
                {
                    ct.ThrowIfCancellationRequested();
                    var content = await File.ReadAllTextAsync(sourcePath, Encoding.UTF8, ct).ConfigureAwait(false);
                    var relPath = ToRelativeSlash(normalizedRoot, sourcePath);
                    docRelPaths[sourcePath] = relPath;
                    project = project.AddDocument(relPath, content, filePath: sourcePath).Project;
                }

                workspace.TryApplyChanges(project.Solution);
            }

            var relEntry = entryPath is null ? null : ToRelativeSlash(normalizedRoot, entryPath);
            return new LoadedDevBoxSolution(workspace, relEntry, totalReferences, docRelPaths);
        }
        catch
        {
            workspace.Dispose();
            throw;
        }
    }

    internal static string NormalizeRoot(string worktreeRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(worktreeRoot);
        var full = PathConfinement.Normalize(worktreeRoot);
        if (!Directory.Exists(full))
        {
            throw new DirectoryNotFoundException($"Worktree directory does not exist: {full}");
        }

        return full;
    }

    internal static (string RelPath, string FullPath) ResolveConfinedPath(string normalizedRoot, string rawRelativePath, bool csharpOnly)
    {
        if (!PathConfinement.TryNormalizeRelative(rawRelativePath, out var clean))
        {
            throw new SecurityException($"Path gate rejected invalid or escaping relative path '{rawRelativePath}'.");
        }

        if (csharpOnly && !clean.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
        {
            throw new SecurityException($"Expected a '.cs' file path; got '{rawRelativePath}'.");
        }

        try
        {
            var full = PathConfinement.ResolveUnder(normalizedRoot, clean, refuseLinks: true);
            return (clean, full);
        }
        catch (ConfinementDenied denied)
        {
            throw new SecurityException($"Path gate rejected path escaping worktree root: '{rawRelativePath}'.", denied);
        }
    }

    internal static string ToRelativeSlash(string normalizedRoot, string fullPath)
        => Path.GetRelativePath(normalizedRoot, fullPath).Replace('\\', '/');

    private async Task<LoadedDevBoxSolution> LoadLooseCSharpFilesAsync(AdhocWorkspace workspace, string normalizedRoot, CancellationToken ct)
    {
        var files = EnumerateFiles(normalizedRoot, "*.cs");
        var projectId = ProjectId.CreateNewId(debugName: "WorktreeAnalysis");
        var info = ProjectInfo.Create(
                projectId,
                VersionStamp.Create(),
                "WorktreeAnalysis",
                "WorktreeAnalysis",
                LanguageNames.CSharp)
            .WithParseOptions(ParseOptions)
            .WithCompilationOptions(new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable))
            .WithMetadataReferences(RuntimePlatformReferences.Value);

        var project = workspace.AddProject(info);
        project = project.AddDocument("__DevBoxImplicitUsings.g.cs", BuildImplicitUsingsSource(includeWeb: false)).Project;

        var docRelPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            var rel = ToRelativeSlash(normalizedRoot, file);
            docRelPaths[file] = rel;
            var content = await File.ReadAllTextAsync(file, Encoding.UTF8, ct).ConfigureAwait(false);
            project = project.AddDocument(rel, content, filePath: file).Project;
        }

        workspace.TryApplyChanges(project.Solution);
        return new LoadedDevBoxSolution(workspace, null, RuntimePlatformReferences.Value.Length, docRelPaths);
    }

    private (string? EntryPath, List<string> ProjectFiles) DiscoverProjects(string normalizedRoot)
    {
        var slnx = Directory.EnumerateFiles(normalizedRoot, "*.slnx", SearchOption.TopDirectoryOnly)
            .OrderBy(static p => p, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
        if (slnx is not null)
        {
            var parsed = ParseSlnxProjects(normalizedRoot, slnx);
            if (parsed.Count > 0)
            {
                return (slnx, parsed);
            }
        }

        var sln = Directory.EnumerateFiles(normalizedRoot, "*.sln", SearchOption.TopDirectoryOnly)
            .OrderBy(static p => p, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
        if (sln is not null)
        {
            var parsed = ParseSlnProjects(normalizedRoot, sln);
            if (parsed.Count > 0)
            {
                return (sln, parsed);
            }
        }

        var csprojs = EnumerateFiles(normalizedRoot, "*.csproj");
        return (csprojs.Count == 1 ? csprojs[0] : null, csprojs);
    }

    private List<string> ParseSlnxProjects(string normalizedRoot, string slnxPath)
    {
        var result = new List<string>();
        try
        {
            var doc = XDocument.Load(slnxPath);
            var slnxDir = Path.GetDirectoryName(slnxPath)!;
            foreach (var elem in doc.Descendants("Project"))
            {
                var pathAttr = elem.Attribute("Path")?.Value;
                if (string.IsNullOrWhiteSpace(pathAttr) || !pathAttr.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var candidate = PathConfinement.Normalize(Path.Combine(slnxDir, pathAttr.Replace('/', Path.DirectorySeparatorChar)));
                if (PathConfinement.IsInside(candidate, normalizedRoot) && File.Exists(candidate))
                {
                    result.Add(candidate);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            logger?.LogDebug(ex, "Could not parse slnx '{SlnxPath}'; falling back to csproj discovery.", slnxPath);
        }

        return [.. result.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    private List<string> ParseSlnProjects(string normalizedRoot, string slnPath)
    {
        var result = new List<string>();
        try
        {
            var slnDir = Path.GetDirectoryName(slnPath)!;
            foreach (var line in File.ReadLines(slnPath))
            {
                if (!line.StartsWith("Project(", StringComparison.Ordinal))
                {
                    continue;
                }

                var parts = line.Split(',');
                if (parts.Length < 2)
                {
                    continue;
                }

                var rawPath = parts[1].Trim().Trim('"');
                if (!rawPath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var candidate = PathConfinement.Normalize(Path.Combine(slnDir, rawPath.Replace('\\', Path.DirectorySeparatorChar)));
                if (PathConfinement.IsInside(candidate, normalizedRoot) && File.Exists(candidate))
                {
                    result.Add(candidate);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger?.LogDebug(ex, "Could not parse sln '{SlnPath}'; falling back to csproj discovery.", slnPath);
        }

        return [.. result.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    private ProjectSpec ParseProjectSpec(string normalizedRoot, string csprojPath)
    {
        var dir = Path.GetDirectoryName(csprojPath)!;
        var name = Path.GetFileNameWithoutExtension(csprojPath);
        var sdk = "Microsoft.NET.Sdk";
        var tfm = "net11.0";
        var implicitUsings = true;
        var nullableEnable = true;
        var isExe = false;
        var hasAspNetRef = false;
        var projRefs = new List<string>();
        var compileRemoves = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            var doc = XDocument.Load(csprojPath);
            var root = doc.Root;
            sdk = root?.Attribute("Sdk")?.Value ?? sdk;

            var tfmText = root?.Descendants("TargetFramework").FirstOrDefault()?.Value.Trim()
                ?? root?.Descendants("TargetFrameworks").FirstOrDefault()?.Value.Split(';', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();
            if (!string.IsNullOrWhiteSpace(tfmText))
            {
                tfm = tfmText;
            }

            var implicitText = root?.Descendants("ImplicitUsings").LastOrDefault()?.Value.Trim();
            if (string.Equals(implicitText, "disable", StringComparison.OrdinalIgnoreCase)
                || string.Equals(implicitText, "false", StringComparison.OrdinalIgnoreCase))
            {
                implicitUsings = false;
            }

            var nullableText = root?.Descendants("Nullable").LastOrDefault()?.Value.Trim();
            if (string.Equals(nullableText, "disable", StringComparison.OrdinalIgnoreCase))
            {
                nullableEnable = false;
            }

            var isTestProj = root?.Descendants("IsTestProject").Any(static e => string.Equals(e.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase)) == true
                || root?.Descendants("IsTestingPlatformApplication").Any(static e => string.Equals(e.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase)) == true;

            var outputType = root?.Descendants("OutputType").LastOrDefault()?.Value.Trim();
            isExe = !isTestProj && (string.Equals(outputType, "Exe", StringComparison.OrdinalIgnoreCase)
                || string.Equals(outputType, "WinExe", StringComparison.OrdinalIgnoreCase)
                || sdk.Contains("Web", StringComparison.OrdinalIgnoreCase));

            hasAspNetRef = root?.Descendants("FrameworkReference")
                .Any(static f => string.Equals(f.Attribute("Include")?.Value, "Microsoft.AspNetCore.App", StringComparison.OrdinalIgnoreCase)) == true;

            foreach (var pr in root?.Descendants("ProjectReference") ?? [])
            {
                var inc = pr.Attribute("Include")?.Value;
                if (string.IsNullOrWhiteSpace(inc) || inc.Contains('*', StringComparison.Ordinal))
                {
                    continue;
                }

                var target = PathConfinement.Normalize(Path.Combine(dir, inc.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar)));
                if (PathConfinement.IsInside(target, normalizedRoot) && File.Exists(target))
                {
                    projRefs.Add(target);
                }
            }

            foreach (var cr in root?.Descendants("Compile") ?? [])
            {
                var rem = cr.Attribute("Remove")?.Value;
                if (!string.IsNullOrWhiteSpace(rem))
                {
                    foreach (var item in rem.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        compileRemoves.Add(item.TrimEnd('*', '/').Replace('\\', '/'));
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            logger?.LogDebug(ex, "Could not inspect csproj XML for '{CsprojPath}'; using SDK defaults.", csprojPath);
        }

        var sources = EnumerateFiles(dir, "*.cs")
            .Where(file =>
            {
                var rel = Path.GetRelativePath(dir, file).Replace('\\', '/');
                return !compileRemoves.Any(prefix => rel.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
            })
            .ToArray();

        return new ProjectSpec(
            Name: name,
            FilePath: csprojPath,
            Directory: dir,
            Sdk: sdk,
            TargetFramework: tfm,
            ImplicitUsings: implicitUsings,
            NullableEnable: nullableEnable,
            IsExecutable: isExe,
            HasAspNetFrameworkReference: hasAspNetRef,
            ProjectReferencePaths: [.. projRefs.Distinct(StringComparer.OrdinalIgnoreCase)],
            SourceFiles: sources);
    }

    private List<MetadataReference> ResolveMetadataReferences(string normalizedRoot, ProjectSpec spec)
    {
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var refs = new List<MetadataReference>();

        void AddFile(string dllPath)
        {
            if (string.IsNullOrWhiteSpace(dllPath) || !File.Exists(dllPath) || !seenPaths.Add(dllPath))
            {
                return;
            }

            var fileName = Path.GetFileName(dllPath);
            if (!seenFileNames.Add(fileName) || !HasManagedMetadata(dllPath))
            {
                return;
            }

            var meta = _metadataCache.GetOrAdd(dllPath, static p => MetadataReference.CreateFromFile(p));
            refs.Add(meta);
        }

        // 1) Base .NET targeting pack (or trusted platform fallback) matching the project's TargetFramework
        var netCorePackRefs = DiscoverTargetingPackPaths("Microsoft.NETCore.App.Ref", spec.TargetFramework);
        foreach (var path in netCorePackRefs.Length > 0 ? netCorePackRefs : GetTrustedPlatformAssemblyPaths())
        {
            AddFile(path);
        }

        // 2) ASP.NET Core targeting pack (or shared framework fallback) if Web SDK or FrameworkReference=Microsoft.AspNetCore.App
        if (spec.Sdk.Contains("Web", StringComparison.OrdinalIgnoreCase) || spec.HasAspNetFrameworkReference)
        {
            var aspNetPackRefs = DiscoverTargetingPackPaths("Microsoft.AspNetCore.App.Ref", spec.TargetFramework);
            foreach (var aspPath in aspNetPackRefs.Length > 0 ? aspNetPackRefs : DiscoverAspNetCoreSharedFrameworkPaths())
            {
                AddFile(aspPath);
            }
        }

        // 3) NuGet & FrameworkReference assemblies from project.assets.json (in project obj/ or local container overlay)
        foreach (var assetsFile in CandidateAssetsFiles(normalizedRoot, spec))
        {
            if (!File.Exists(assetsFile))
            {
                continue;
            }

            foreach (var assetDll in ReadCompileAssembliesFromAssets(assetsFile, spec.TargetFramework))
            {
                AddFile(assetDll);
            }

            break;
        }

        return refs;
    }

    private static IEnumerable<string> CandidateAssetsFiles(string normalizedRoot, ProjectSpec spec)
    {
        yield return Path.Combine(spec.Directory, "obj", "project.assets.json");

        var artifactsAssets = Path.Combine(normalizedRoot, "artifacts", "obj", spec.Name, "project.assets.json");
        yield return artifactsAssets;

        var overlayRoot = Environment.GetEnvironmentVariable("INTOCHAT_BUILD_OVERLAY_ROOT");
        if (string.IsNullOrWhiteSpace(overlayRoot) && Directory.Exists("/tmp/intochat-build"))
        {
            overlayRoot = "/tmp/intochat-build";
        }

        if (!string.IsNullOrWhiteSpace(overlayRoot))
        {
            yield return Path.Combine(overlayRoot, spec.Name, "obj", "project.assets.json");
            yield return Path.Combine(overlayRoot, "obj", spec.Name, "project.assets.json");
        }
    }

    private IEnumerable<string> ReadCompileAssembliesFromAssets(string assetsPath, string preferredTfm)
    {
        var results = new List<string>();
        try
        {
            using var stream = File.OpenRead(assetsPath);
            using var doc = JsonDocument.Parse(stream);
            var root = doc.RootElement;

            var packageFolders = new List<string>();
            if (root.TryGetProperty("packageFolders", out var foldersElem) && foldersElem.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in foldersElem.EnumerateObject())
                {
                    if (Directory.Exists(prop.Name))
                    {
                        packageFolders.Add(prop.Name);
                    }
                }
            }

            var envNuget = Environment.GetEnvironmentVariable("NUGET_PACKAGES");
            if (!string.IsNullOrWhiteSpace(envNuget) && Directory.Exists(envNuget))
            {
                packageFolders.Add(envNuget);
            }

            var userNuget = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
            if (Directory.Exists(userNuget))
            {
                packageFolders.Add(userNuget);
            }

            var libraryPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (root.TryGetProperty("libraries", out var librariesElem) && librariesElem.ValueKind == JsonValueKind.Object)
            {
                foreach (var lib in librariesElem.EnumerateObject())
                {
                    if (lib.Value.TryGetProperty("type", out var libType)
                        && string.Equals(libType.GetString(), "package", StringComparison.OrdinalIgnoreCase)
                        && lib.Value.TryGetProperty("path", out var pathProp)
                        && pathProp.GetString() is { } relPkgPath)
                    {
                        libraryPaths[lib.Name] = relPkgPath;
                    }
                }
            }

            if (!root.TryGetProperty("targets", out var targetsElem) || targetsElem.ValueKind != JsonValueKind.Object)
            {
                return results;
            }

            JsonElement? targetObj = null;
            foreach (var target in targetsElem.EnumerateObject())
            {
                if (target.Name.StartsWith(preferredTfm, StringComparison.OrdinalIgnoreCase))
                {
                    targetObj = target.Value;
                    break;
                }

                targetObj ??= target.Value;
            }

            if (targetObj is not { ValueKind: JsonValueKind.Object } selectedTarget)
            {
                return results;
            }

            foreach (var pkg in selectedTarget.EnumerateObject())
            {
                if (!libraryPaths.TryGetValue(pkg.Name, out var pkgRelPath))
                {
                    continue;
                }

                var compileObj = pkg.Value.TryGetProperty("compile", out var c) && c.ValueKind == JsonValueKind.Object
                    ? c
                    : (pkg.Value.TryGetProperty("runtime", out var r) && r.ValueKind == JsonValueKind.Object ? r : default);

                if (compileObj.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                foreach (var item in compileObj.EnumerateObject())
                {
                    if (!item.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var relDll = item.Name.Replace('/', Path.DirectorySeparatorChar);
                    foreach (var folder in packageFolders)
                    {
                        var full = Path.Combine(folder, pkgRelPath.Replace('/', Path.DirectorySeparatorChar), relDll);
                        if (File.Exists(full))
                        {
                            results.Add(full);
                            break;
                        }
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            logger?.LogDebug(ex, "Could not read project.assets.json at '{AssetsPath}'.", assetsPath);
        }

        return results;
    }

    private static IEnumerable<string> GetTrustedPlatformAssemblyPaths()
    {
        var tpa = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string;
        if (string.IsNullOrWhiteSpace(tpa))
        {
            yield return typeof(object).Assembly.Location;
            yield break;
        }

        foreach (var path in tpa.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var fileName = Path.GetFileName(path);
            if (fileName.StartsWith("System.", StringComparison.OrdinalIgnoreCase)
                || fileName.StartsWith("Microsoft.CSharp", StringComparison.OrdinalIgnoreCase)
                || fileName.StartsWith("Microsoft.VisualBasic", StringComparison.OrdinalIgnoreCase)
                || fileName.Equals("mscorlib.dll", StringComparison.OrdinalIgnoreCase)
                || fileName.Equals("netstandard.dll", StringComparison.OrdinalIgnoreCase))
            {
                yield return path;
            }
        }
    }

    private static bool HasManagedMetadata(string dllPath)
    {
        try
        {
            using var stream = File.OpenRead(dllPath);
            using var pe = new PEReader(stream);
            return pe.HasMetadata;
        }
        catch (Exception ex) when (ex is IOException or BadImageFormatException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string[] DiscoverTargetingPackPaths(string packName, string targetFramework)
    {
        var coreLoc = typeof(object).Assembly.Location;
        var coreDir = Path.GetDirectoryName(coreLoc);
        var sharedRoot = string.IsNullOrEmpty(coreDir) ? null : Path.GetDirectoryName(Path.GetDirectoryName(coreDir));
        var dotnetRoot = string.IsNullOrEmpty(sharedRoot) ? null : Path.GetDirectoryName(sharedRoot);
        if (string.IsNullOrEmpty(dotnetRoot))
        {
            return [];
        }

        var packRoot = Path.Combine(dotnetRoot, "packs", packName);
        if (!Directory.Exists(packRoot))
        {
            return [];
        }

        var tfm = string.IsNullOrWhiteSpace(targetFramework) ? "net11.0" : targetFramework.Trim();
        var majorPrefix = tfm.StartsWith("net", StringComparison.OrdinalIgnoreCase) && tfm.Contains('.', StringComparison.Ordinal)
            ? tfm[3..tfm.IndexOf('.', StringComparison.Ordinal)] + "."
            : string.Empty;

        var candidates = Directory.EnumerateDirectories(packRoot)
            .Select(dir => (Dir: dir, Version: Path.GetFileName(dir), RefDir: Path.Combine(dir, "ref", tfm)))
            .Where(static x => Directory.Exists(x.RefDir))
            .OrderByDescending(x => majorPrefix.Length > 0 && x.Version.StartsWith(majorPrefix, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(static x => !x.Version.Contains('-', StringComparison.Ordinal))
            .ThenByDescending(static x => x.Version, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (candidates.Length == 0)
        {
            return [];
        }

        return Directory.GetFiles(candidates[0].RefDir, "*.dll");
    }

    private static IEnumerable<string> DiscoverAspNetCoreSharedFrameworkPaths()
    {
        var coreLoc = typeof(object).Assembly.Location;
        var coreDir = Path.GetDirectoryName(coreLoc);
        if (string.IsNullOrEmpty(coreDir))
        {
            return [];
        }

        var versionDir = Path.GetFileName(coreDir);
        var sharedRoot = Path.GetDirectoryName(Path.GetDirectoryName(coreDir));
        if (string.IsNullOrEmpty(sharedRoot))
        {
            return [];
        }

        var aspNetDir = Path.Combine(sharedRoot, "Microsoft.AspNetCore.App", versionDir);
        if (!Directory.Exists(aspNetDir))
        {
            var parent = Path.Combine(sharedRoot, "Microsoft.AspNetCore.App");
            if (!Directory.Exists(parent))
            {
                return [];
            }

            aspNetDir = Directory.EnumerateDirectories(parent)
                .OrderByDescending(static d => d, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault() ?? string.Empty;
        }

        return !string.IsNullOrEmpty(aspNetDir) && Directory.Exists(aspNetDir)
            ? Directory.EnumerateFiles(aspNetDir, "*.dll")
            : [];
    }

    private static List<ProjectSpec> TopologicalSort(List<ProjectSpec> specs)
    {
        var byPath = specs.ToDictionary(static s => s.FilePath, StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ordered = new List<ProjectSpec>(specs.Count);

        void Visit(ProjectSpec spec)
        {
            if (!visited.Add(spec.FilePath))
            {
                return;
            }

            foreach (var depPath in spec.ProjectReferencePaths)
            {
                if (byPath.TryGetValue(depPath, out var dep))
                {
                    Visit(dep);
                }
            }

            ordered.Add(spec);
        }

        foreach (var spec in specs)
        {
            Visit(spec);
        }

        return ordered;
    }

    private static List<string> EnumerateFiles(string root, string searchPattern)
    {
        var results = new List<string>();
        var pending = new Stack<string>([root]);

        while (pending.Count > 0)
        {
            var dir = pending.Pop();
            foreach (var sub in Directory.EnumerateDirectories(dir))
            {
                var name = Path.GetFileName(sub);
                if (!name.StartsWith('.') && !SkippedDirectories.Contains(name))
                {
                    var info = new DirectoryInfo(sub);
                    if (!info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    {
                        pending.Push(sub);
                    }
                }
            }

            foreach (var file in Directory.EnumerateFiles(dir, searchPattern))
            {
                var info = new FileInfo(file);
                if (!info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    results.Add(file);
                }
            }
        }

        results.Sort(StringComparer.OrdinalIgnoreCase);
        return results;
    }

    private static string BuildImplicitUsingsSource(bool includeWeb)
    {
        var sb = new StringBuilder();
        foreach (var ns in CoreDefaultUsings)
        {
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"global using global::{ns};"));
        }

        if (includeWeb)
        {
            foreach (var ns in WebDefaultUsings)
            {
                sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"global using global::{ns};"));
            }
        }

        return sb.ToString();
    }

    private static MetadataReference[] LoadRuntimePlatformReferences()
    {
        var list = new List<MetadataReference>();
        foreach (var path in GetTrustedPlatformAssemblyPaths())
        {
            if (File.Exists(path))
            {
                list.Add(MetadataReference.CreateFromFile(path));
            }
        }

        return list.Count == 0
            ? [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)]
            : [.. list];
    }
}
