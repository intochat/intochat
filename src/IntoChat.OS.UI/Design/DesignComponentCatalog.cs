using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using DigitalBrain.UI;

namespace IntoChat.OS.UI;

public sealed record DesignComponentBinding(
    string Component,
    string FlutterSymbol,
    string CSharpSnippet,
    string FlutterTemplate,
    Type OwnerType,
    string MemberName,
    string? CatalogKind)
{
    public const string PublicFlutterBarrel = "package:intochat_os_flutter_shell/intochat_os_ui.dart";
    public string CombinedCodeConnectTemplate => $"// C# Kit: {CSharpSnippet}\n{FlutterTemplate}";
}

public static class DesignComponentCatalog
{
    private static readonly JsonWriterOptions IndentedUtf8Json = new()
    {
        Indented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static readonly string[] RuntimeAllowedComponentPrefixes = ["Control/", "Data/", "Display/"];

    public static readonly IReadOnlySet<string> IcSemanticTokens = BuildSemanticTokens();

    private static readonly Lazy<IReadOnlySet<string>> DefaultRuntimeAllowedComponents =
        new(static () => BuildRuntimeAllowList(DiscoverKitOnly()));

    public static IReadOnlySet<string> RuntimeAllowedComponents => DefaultRuntimeAllowedComponents.Value;

    public static IReadOnlyList<DesignComponentBinding> DiscoverWithKit(params Type[] extraRoots)
    {
        ArgumentNullException.ThrowIfNull(extraRoots);
        return extraRoots.Length == 0
            ? DiscoverKitOnly()
            : Discover([typeof(Kit), typeof(Badge), typeof(Toast), .. extraRoots]);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "DesignComponentCatalog inspects explicitly passed UI Kit contract root types whose public methods are preserved.")]
    public static IReadOnlyList<DesignComponentBinding> Discover(params Type[] roots)
    {
        ArgumentNullException.ThrowIfNull(roots);
        var entries = new List<DesignComponentBinding>();
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        foreach (var type in roots.Distinct())
        {
            AddTypeBindings(type, entries);
            foreach (var method in type.GetMethods(flags))
            {
                if (!method.IsSpecialName) { AddMemberBindings(type, method, method.Name, entries); }
            }
        }
        return [.. entries.OrderBy(static e => e.Component, StringComparer.Ordinal)];
    }

    public static string GenerateCodeConnectJson(IEnumerable<DesignComponentBinding> bindings)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        using var buffer = new MemoryStream();
        WriteCodeConnectPayload(buffer, bindings.OrderBy(static b => b.Component, StringComparer.Ordinal));
        return Encoding.UTF8.GetString(buffer.ToArray()).Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";
    }

    public static IReadOnlySet<string> GetRuntimeAllowList(params Type[] extraRoots)
        => extraRoots.Length == 0
            ? RuntimeAllowedComponents
            : BuildRuntimeAllowList(DiscoverWithKit(extraRoots));

    public static bool IsRuntimeComponentAllowed(string? component, IReadOnlySet<string>? allowList = null)
    {
        if (string.IsNullOrWhiteSpace(component)) { return false; }
        var trimmed = component.Trim();
        return HasAllowedRuntimePrefix(trimmed) && (allowList ?? RuntimeAllowedComponents).Contains(trimmed);
    }

    public static bool IsSemanticTokenAllowed(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) { return false; }
        var normalized = token.Trim();
        const string prefix = "IcSemantic.";
        if (normalized.StartsWith(prefix, StringComparison.Ordinal)) { normalized = normalized[prefix.Length..]; }
        return IcSemanticTokens.Contains(normalized);
    }

    private static List<DesignComponentBinding> DiscoverKitOnly()
    {
        var entries = new List<DesignComponentBinding>();
        CollectTypeBindings(typeof(Kit), entries);
        CollectTypeBindings(typeof(Badge), entries);
        CollectTypeBindings(typeof(Toast), entries);
        return [.. entries.OrderBy(static e => e.Component, StringComparer.Ordinal)];
    }

    private static void CollectTypeBindings([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods)] Type type, List<DesignComponentBinding> entries)
    {
        AddTypeBindings(type, entries);
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        foreach (var method in type.GetMethods(flags))
        {
            if (!method.IsSpecialName) { AddMemberBindings(type, method, method.Name, entries); }
        }
    }

    private static void AddTypeBindings(Type type, List<DesignComponentBinding> entries)
        => AddMemberBindings(type, type, type.Name, entries);

    private static void AddMemberBindings(Type ownerType, MemberInfo member, string memberName, List<DesignComponentBinding> entries)
    {
        foreach (var attr in member.GetCustomAttributes<DesignComponentAttribute>(inherit: false))
        {
            entries.Add(new DesignComponentBinding(attr.Component, attr.FlutterSymbol, attr.CSharpSnippet, attr.FlutterTemplate, ownerType, memberName, attr.CatalogKind));
        }
    }

    private static void WriteCodeConnectPayload(MemoryStream buffer, IEnumerable<DesignComponentBinding> sorted)
    {
        using var writer = new Utf8JsonWriter(buffer, IndentedUtf8Json);
        writer.WriteStartObject();
        writer.WriteStartArray("links");
        foreach (var item in sorted)
        {
            writer.WriteStartObject();
            writer.WriteString("component", item.Component);
            writer.WriteString("importPath", DesignComponentBinding.PublicFlutterBarrel);
            writer.WriteString("language", "flutter");
            writer.WriteString("name", item.FlutterSymbol);
            writer.WriteString("template", item.CombinedCodeConnectTemplate);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteNumber("version", 1);
        writer.WriteEndObject();
    }

    private static bool HasAllowedRuntimePrefix(string component)
        => RuntimeAllowedComponentPrefixes.Any(prefix => component.StartsWith(prefix, StringComparison.Ordinal));

    private static HashSet<string> BuildRuntimeAllowList(IEnumerable<DesignComponentBinding> bindings)
    {
        var allowed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var binding in bindings)
        {
            if (HasAllowedRuntimePrefix(binding.Component)) { _ = allowed.Add(binding.Component); }
        }
        return allowed;
    }

    private static FrozenSet<string> BuildSemanticTokens()
    {
        string[] warmPaperPascal =
        [
            nameof(DesignTokens.WarmPaperLight.SurfacePage), nameof(DesignTokens.WarmPaperLight.SurfaceSunk), nameof(DesignTokens.WarmPaperLight.SurfaceCard),
            nameof(DesignTokens.WarmPaperLight.SurfaceElevated), nameof(DesignTokens.WarmPaperLight.SurfaceInk), nameof(DesignTokens.WarmPaperLight.SurfaceChrome),
            nameof(DesignTokens.WarmPaperLight.SurfaceTitleBarFocused), nameof(DesignTokens.WarmPaperLight.SurfaceTitleBarBlurred), nameof(DesignTokens.WarmPaperLight.InkStrong),
            nameof(DesignTokens.WarmPaperLight.InkBody), nameof(DesignTokens.WarmPaperLight.InkMuted), nameof(DesignTokens.WarmPaperLight.InkSubtle),
            nameof(DesignTokens.WarmPaperLight.InkOnInk), nameof(DesignTokens.WarmPaperLight.InkOnAccent), nameof(DesignTokens.WarmPaperLight.BorderHairline),
            nameof(DesignTokens.WarmPaperLight.BorderInput), nameof(DesignTokens.WarmPaperLight.BorderStrong), nameof(DesignTokens.WarmPaperLight.BorderSpecular),
            nameof(DesignTokens.WarmPaperLight.BorderChrome), nameof(DesignTokens.WarmPaperLight.AccentPrimary), nameof(DesignTokens.WarmPaperLight.AccentHover),
            nameof(DesignTokens.WarmPaperLight.AccentCopy), nameof(DesignTokens.WarmPaperLight.StatusDone), nameof(DesignTokens.WarmPaperLight.StatusDoneBg),
            nameof(DesignTokens.WarmPaperLight.StatusWorking), nameof(DesignTokens.WarmPaperLight.StatusWorkingBg), nameof(DesignTokens.WarmPaperLight.StatusError),
            nameof(DesignTokens.WarmPaperLight.StatusErrorBg), nameof(DesignTokens.WarmPaperLight.StatusIdle), nameof(DesignTokens.WarmPaperLight.ChartContext),
            nameof(DesignTokens.WarmPaperLight.AccentTint), nameof(DesignTokens.WarmPaperLight.AccentRing), nameof(DesignTokens.WarmPaperLight.OverlayHover),
            nameof(DesignTokens.WarmPaperLight.OverlaySelected),
        ];
        string[] shellTokens = ["accentOnInk", "windowFocusHalo", "statusNeedsYou", "statusNeedsYouBg", "surfaceBubbleMine", "inkOnBubbleMine", "overlayBarHover"];
        return warmPaperPascal.Select(static s => char.ToLowerInvariant(s[0]) + s[1..]).Concat(shellTokens).ToFrozenSet(StringComparer.Ordinal);
    }
}
