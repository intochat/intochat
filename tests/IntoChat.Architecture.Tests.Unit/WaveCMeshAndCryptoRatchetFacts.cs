using System.Reflection;
using System.Xml.Linq;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.Identity.Mesh;
using IntoChat.Software.Mesh.Contracts;
using IntoChat.Telemetry;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.Extensions.Hosting;
using Orleans;
using Xunit;

namespace IntoChat.Architecture.Tests.Unit;

public sealed class WaveCMeshAndCryptoRatchetFacts
{
    private static string RepoRoot => FindRepoRoot();

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "IntoChat.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate IntoChat.slnx from AppContext.BaseDirectory.");
    }

    private static System.Reflection.Assembly RequireAssembly(string assemblyName)
    {
        var assembly = ProductionArchitecture.Assemblies.FirstOrDefault(a =>
            string.Equals(a.GetName().Name, assemblyName, StringComparison.Ordinal));
        Assert.NotNull(assembly);
        return assembly!;
    }

    private static Type RequireType(string assemblyName, string fullTypeName)
    {
        var assembly = RequireAssembly(assemblyName);
        var type = ProductionArchitecture.Types.FirstOrDefault(t =>
            t.Assembly == assembly && string.Equals(t.FullName, fullTypeName, StringComparison.Ordinal));
        Assert.NotNull(type);
        return type!;
    }

    private static CompilationUnitSyntax ParseSyntaxRoot(params string[] relativePathSegments)
    {
        var path = Path.Combine([RepoRoot, .. relativePathSegments]);
        var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(path));
        return tree.GetCompilationUnitRoot();
    }

    private static Dictionary<string, Dictionary<string, string>> ParseTomlSections(string path)
    {
        var sections = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        var currentSection = string.Empty;
        string? activeKey = null;
        var activeValue = new System.Text.StringBuilder();
        var bracketDepth = 0;

        foreach (var rawLine in File.ReadAllLines(path))
        {
            var line = StripTomlComment(rawLine).Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (activeKey is not null)
            {
                activeValue.Append(' ').Append(line);
                bracketDepth += CountBracketDelta(line);
                if (bracketDepth <= 0)
                {
                    sections[currentSection][activeKey] = activeValue.ToString().Trim();
                    activeKey = null;
                    activeValue.Clear();
                    bracketDepth = 0;
                }

                continue;
            }

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                currentSection = line[1..^1].Trim();
                if (!sections.ContainsKey(currentSection))
                {
                    sections[currentSection] = new Dictionary<string, string>(StringComparer.Ordinal);
                }

                continue;
            }

            var eq = line.IndexOf('=', StringComparison.Ordinal);
            if (eq <= 0)
            {
                continue;
            }

            if (!sections.TryGetValue(currentSection, out var table))
            {
                table = new Dictionary<string, string>(StringComparer.Ordinal);
                sections[currentSection] = table;
            }

            var key = line[..eq].Trim();
            var value = line[(eq + 1)..].Trim();
            bracketDepth = CountBracketDelta(value);
            if (bracketDepth > 0)
            {
                activeKey = key;
                activeValue.Clear().Append(value);
            }
            else
            {
                table[key] = value;
            }
        }

        return sections;
    }

    private static string StripTomlComment(string line)
    {
        var inString = false;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == '"' && (i == 0 || line[i - 1] != '\\'))
            {
                inString = !inString;
            }
            else if (line[i] == '#' && !inString)
            {
                return line[..i];
            }
        }

        return line;
    }

    private static int CountBracketDelta(string text)
    {
        var delta = 0;
        var inString = false;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '"' && (i == 0 || text[i - 1] != '\\'))
            {
                inString = !inString;
            }
            else if (!inString)
            {
                if (text[i] == '[')
                {
                    delta++;
                }
                else if (text[i] == ']')
                {
                    delta--;
                }
            }
        }

        return delta;
    }

    private static string[] ParseTomlStringArray(string arrayValue)
    {
        var trimmed = arrayValue.Trim();
        Assert.True(trimmed.StartsWith('[') && trimmed.EndsWith(']'), $"Expected TOML array, got: {arrayValue}");
        return trimmed[1..^1]
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(static item => item.Trim().Trim('"'))
            .Where(static item => item.Length > 0)
            .ToArray();
    }

    private static IReadOnlyList<string> ProjectReferenceNames(string csprojPath)
        => XDocument.Load(csprojPath)
            .Descendants("ProjectReference")
            .Select(static r => r.Attribute("Include")?.Value)
            .OfType<string>()
            .Select(static include => Path.GetFileNameWithoutExtension(include.Replace('\\', '/')))
            .ToList();

    [Fact]
    public void IntoChatNetCrate_UsesIrohBlobsAndOpenMlsWithPermissiveLicenseConfig()
    {
        var crateDir = Path.Combine(RepoRoot, "native", "intochat_net");
        var cargoSections = ParseTomlSections(Path.Combine(crateDir, "Cargo.toml"));
        Assert.True(cargoSections.TryGetValue("package", out var packageSection));
        Assert.Equal("MIT OR Apache-2.0", packageSection!["license"].Trim('"'));

        Assert.True(cargoSections.TryGetValue("dependencies", out var dependencies));
        Assert.True(dependencies!.ContainsKey("iroh"), "Cargo.toml must declare iroh dependency.");
        Assert.True(dependencies.ContainsKey("iroh-blobs"), "Cargo.toml must declare iroh-blobs dependency.");
        Assert.True(dependencies.ContainsKey("openmls"), "Cargo.toml must declare openmls dependency.");

        var denySections = ParseTomlSections(Path.Combine(crateDir, "deny.toml"));
        Assert.True(denySections.TryGetValue("licenses", out var licensesSection));
        var allowedLicenses = ParseTomlStringArray(licensesSection!["allow"]);
        Assert.NotEmpty(allowedLicenses);
        Assert.DoesNotContain(allowedLicenses, static lic => lic.Contains("GPL", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(allowedLicenses, static lic => lic.Contains("AGPL", StringComparison.OrdinalIgnoreCase));

        // Verify C header declares the entry points referenced by IntoChatNetInterop [LibraryImport].
        var interopRoot = ParseSyntaxRoot("software", "intochat", "mesh", "Runtime", "Mesh", "Transport", "IntoChatNetInterop.cs");
        var entryPoints = interopRoot.DescendantNodes()
            .OfType<AttributeSyntax>()
            .Where(static a => a.Name.ToString() is "LibraryImport" or "LibraryImportAttribute")
            .SelectMany(static a => a.ArgumentList?.Arguments ?? default)
            .Where(static arg => string.Equals(arg.NameEquals?.Name.Identifier.ValueText, "EntryPoint", StringComparison.Ordinal))
            .Select(static arg => (arg.Expression as LiteralExpressionSyntax)?.Token.ValueText)
            .OfType<string>()
            .ToArray();
        Assert.NotEmpty(entryPoints);

        var headerContent = File.ReadAllText(Path.Combine(crateDir, "include", "intochat_net.h"));
        foreach (var entryPoint in entryPoints)
        {
            Assert.Contains(entryPoint + "(", headerContent, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void MeshSoftware_UsesSourceGeneratedLibraryImportAnd4TierFallback()
    {
        _ = RequireType("IntoChat.Software.Mesh", "IntoChat.Software.Mesh.Runtime.Mesh.Transport.IntoChatNetInterop");
        _ = RequireType("IntoChat.Software.Mesh", "IntoChat.Software.Mesh.Runtime.Mesh.Transport.IrohMeshTransport");

        var interopRoot = ParseSyntaxRoot("software", "intochat", "mesh", "Runtime", "Mesh", "Transport", "IntoChatNetInterop.cs");
        var attributeNames = interopRoot.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .SelectMany(static m => m.AttributeLists)
            .SelectMany(static list => list.Attributes)
            .Select(static attr => attr.Name.ToString())
            .ToList();

        Assert.Contains(attributeNames, static name => name is "LibraryImport" or "LibraryImportAttribute");
        Assert.DoesNotContain(attributeNames, static name => name is "DllImport" or "DllImportAttribute");

        var transportRoot = ParseSyntaxRoot("software", "intochat", "mesh", "Runtime", "Mesh", "Transport", "IrohMeshTransport.cs");
        var accessedMembers = transportRoot.DescendantNodes()
            .OfType<MemberAccessExpressionSyntax>()
            .Select(static ma => ma.Name.Identifier.ValueText)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Contains(nameof(IntoChatTelemetry.MeshConnectionPath), accessedMembers);
        Assert.Contains(nameof(IntoChatTelemetry.MeshQuicRttMs), accessedMembers);
        Assert.Contains(nameof(IntoChatTelemetry.MeshRelayFallbackCount), accessedMembers);
    }

    [Fact]
    public void Stage11_MeshSyncSplitsControlGrainAndBackgroundWorkerWithoutGrainSuffix()
    {
        var meshSyncType = RequireType("IntoChat.Software.Mesh", "IntoChat.Software.Mesh.Runtime.Mesh.Sync.MeshSync");
        Assert.True(typeof(IMeshSync).IsAssignableFrom(meshSyncType), "MeshSync must implement IMeshSync.");
        Assert.True(typeof(IRemindable).IsAssignableFrom(meshSyncType), "MeshSync must implement IRemindable.");

        Assert.DoesNotContain(
            ProductionArchitecture.Types,
            static t => string.Equals(t.Name, "MeshSyncGrain", StringComparison.Ordinal));

        var workerType = RequireType("IntoChat.Software.Mesh", "IntoChat.Software.Mesh.Runtime.Mesh.Sync.MeshSyncWorker");
        Assert.True(typeof(BackgroundService).IsAssignableFrom(workerType), "MeshSyncWorker must derive from BackgroundService.");

        var mlsServiceType = RequireType("IntoChat.Software.Mesh", "IntoChat.Software.Mesh.Runtime.Mesh.Mls.MlsGroupService");
        Assert.True(typeof(IMlsGroupService).IsAssignableFrom(mlsServiceType), "MlsGroupService must implement IMlsGroupService.");

        var blobSourceType = RequireType("IntoChat.Software.Mesh", "IntoChat.Software.Mesh.Runtime.Mesh.Blobs.IrohBlobPeerModelSource");
        Assert.True(typeof(IPeerModelBlobSource).IsAssignableFrom(blobSourceType), "IrohBlobPeerModelSource must implement IPeerModelBlobSource.");

        var meshSyncRoot = ParseSyntaxRoot("software", "intochat", "mesh", "Runtime", "Mesh", "Sync", "MeshSync.cs");
        var callsConfigureAwaitFalse = meshSyncRoot.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Any(static inv => inv.Expression is MemberAccessExpressionSyntax ma
                && string.Equals(ma.Name.Identifier.ValueText, "ConfigureAwait", StringComparison.Ordinal)
                && inv.ArgumentList.Arguments.Count == 1
                && inv.ArgumentList.Arguments[0].Expression.IsKind(SyntaxKind.FalseLiteralExpression));
        Assert.False(callsConfigureAwaitFalse, "MeshSync grain must never call ConfigureAwait(false).");
    }

    [Fact]
    public void Stage11_SpacesAndAssistantUsePureSdkSeamsWithoutPeerSoftwareReferences()
    {
        var spacesCsproj = Path.Combine(RepoRoot, "software", "intochat", "spaces", "IntoChat.Software.Spaces.csproj");
        var assistantCsproj = Path.Combine(RepoRoot, "software", "intochat", "assistant", "IntoChat.Software.Assistant.csproj");

        Assert.DoesNotContain("IntoChat.Software.Mesh", ProjectReferenceNames(spacesCsproj), StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("IntoChat.Software.Mesh", ProjectReferenceNames(assistantCsproj), StringComparer.OrdinalIgnoreCase);

        var spacesAssembly = RequireAssembly("IntoChat.Software.Spaces");
        var assistantAssembly = RequireAssembly("IntoChat.Software.Assistant");
        Assert.DoesNotContain(
            spacesAssembly.GetReferencedAssemblies(),
            static r => string.Equals(r.Name, "IntoChat.Software.Mesh", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(
            assistantAssembly.GetReferencedAssemblies(),
            static r => string.Equals(r.Name, "IntoChat.Software.Mesh", StringComparison.OrdinalIgnoreCase));

        var spaceType = RequireType("IntoChat.Software.Spaces", "IntoChat.Software.Spaces.Internal.Space");
        Assert.Contains(
            spaceType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .SelectMany(static c => c.GetParameters()),
            static p => p.ParameterType == typeof(IMlsGroupService));
        Assert.NotNull(spaceType.GetMethod("SetRoomSafeAiConsentAsync", BindingFlags.Public | BindingFlags.Instance));

        var downloaderType = RequireType("IntoChat.Software.Assistant", "IntoChat.Software.Assistant.Internal.Provisioning.ResumableCasDownloader");
        Assert.Contains(
            downloaderType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .SelectMany(static c => c.GetParameters()),
            static p => p.ParameterType == typeof(IPeerModelBlobSource));
    }

    [Fact]
    public void Stage12_CallsProvidesP2pWebRtcAndMlsSFrameWithoutPeerProjectReference()
    {
        var callsCsproj = Path.Combine(RepoRoot, "software", "intochat", "calls", "IntoChat.Software.Calls.csproj");
        Assert.DoesNotContain("IntoChat.Software.Mesh", ProjectReferenceNames(callsCsproj), StringComparer.OrdinalIgnoreCase);

        var callsAssembly = RequireAssembly("IntoChat.Software.Calls");
        Assert.DoesNotContain(
            callsAssembly.GetReferencedAssemblies(),
            static r => string.Equals(r.Name, "IntoChat.Software.Mesh", StringComparison.OrdinalIgnoreCase));

        _ = RequireType("IntoChat.Software.Calls", "IntoChat.Software.Calls.Internal.P2pWebRtcCallTransport");
        _ = RequireType("IntoChat.Software.Calls", "IntoChat.Software.Calls.Internal.MlsSFrameKeyProvider");

        Assert.Equal("intochat.calls.transport_mode", IntoChatTelemetry.CallsTransportMode.Name);
        Assert.Equal("intochat.calls.sframe_key_rotations", IntoChatTelemetry.CallsSFrameKeyRotations.Name);
        Assert.Equal("intochat.mesh.devices_paired", IntoChatTelemetry.MeshDevicesPaired.Name);
    }
}
