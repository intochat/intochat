using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using DigitalBrain.UI;

namespace IntoChat.OS.UI;

/// <summary>
/// Resolved design-system component contract discovered from <see cref="DesignComponentAttribute"/> annotations
/// across C# UI builders, control contracts, and view nodes.
/// </summary>
/// <param name="Component">Canonical FigCraft component name (for example <c>"Control/Button"</c>).</param>
/// <param name="FlutterSymbol">Public Flutter widget class exported by <c>package:intochat_os_flutter_shell/intochat_os_ui.dart</c>.</param>
/// <param name="CSharpSnippet">Canonical C# <see cref="Kit"/> / control-kit snippet.</param>
/// <param name="FlutterTemplate">FigCraft CodeConnect Flutter instantiation template.</param>
/// <param name="OwnerType">The C# type declaring this binding.</param>
/// <param name="MemberName">The C# method or type name declaring this binding.</param>
/// <param name="CatalogKind">Optional view-node or control-neuron catalog kind for UI Gallery lookup.</param>
public sealed record DesignComponentBinding(
    string Component,
    string FlutterSymbol,
    string CSharpSnippet,
    string FlutterTemplate,
    Type OwnerType,
    string MemberName,
    string? CatalogKind)
{
    /// <summary>Canonical public Flutter UI barrel URI used by CodeConnect so internal <c>src/</c> reorganizations never break design links.</summary>
    public const string PublicFlutterBarrel = "package:intochat_os_flutter_shell/intochat_os_ui.dart";

    /// <summary>Combined CodeConnect template pairing the C# Neuron UI Kit call and the Flutter widget template.</summary>
    public string CombinedCodeConnectTemplate => $"// C# Kit: {CSharpSnippet}\n{FlutterTemplate}";
}

/// <summary>
/// Single runtime and build-time catalog of <see cref="DesignComponentAttribute"/> bindings across <c>DigitalBrain.UI</c>,
/// <c>IntoChat.OS.UI.Kit</c>, and <c>ScreenControlKit</c>. Powers CodeConnect JSON generation, architecture verification,
/// and live UI Gallery SDK documentation without regex scraping or cross-repo sibling assumptions.
/// </summary>
public static class DesignComponentCatalog
{
    private static readonly JsonWriterOptions IndentedUtf8Json = new()
    {
        Indented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Discovers all <see cref="DesignComponentBinding"/> entries across <see cref="Kit"/> and the supplied extra contract types, sorted by <see cref="DesignComponentBinding.Component"/>.</summary>
    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "DesignComponentCatalog inspects explicitly passed UI Kit contract root types whose public methods are preserved.")]
    public static IReadOnlyList<DesignComponentBinding> DiscoverWithKit(params Type[] extraRoots)
    {
        ArgumentNullException.ThrowIfNull(extraRoots);
        Type[] allRoots = [typeof(Kit), typeof(Badge), typeof(Toast), .. extraRoots];
        return Discover(allRoots);
    }

    /// <summary>Discovers all <see cref="DesignComponentBinding"/> entries across the supplied UI contract types, sorted by <see cref="DesignComponentBinding.Component"/>.</summary>
    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "DesignComponentCatalog inspects explicitly passed UI Kit contract root types whose public methods are preserved.")]
    public static IReadOnlyList<DesignComponentBinding> Discover(params Type[] roots)
    {
        ArgumentNullException.ThrowIfNull(roots);
        var entries = new List<DesignComponentBinding>();
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

        foreach (var type in roots.Distinct())
        {
            foreach (var attr in type.GetCustomAttributes<DesignComponentAttribute>(inherit: false))
            {
                entries.Add(new DesignComponentBinding(
                    attr.Component,
                    attr.FlutterSymbol,
                    attr.CSharpSnippet,
                    attr.FlutterTemplate,
                    type,
                    type.Name,
                    attr.CatalogKind));
            }

            foreach (var method in type.GetMethods(flags))
            {
                if (method.IsSpecialName) { continue; }
                foreach (var attr in method.GetCustomAttributes<DesignComponentAttribute>(inherit: false))
                {
                    entries.Add(new DesignComponentBinding(
                        attr.Component,
                        attr.FlutterSymbol,
                        attr.CSharpSnippet,
                        attr.FlutterTemplate,
                        type,
                        method.Name,
                        attr.CatalogKind));
                }
            }
        }

        return [.. entries.OrderBy(static e => e.Component, StringComparer.Ordinal)];
    }

    /// <summary>Serializes the discovered bindings into the deterministic FigCraft <c>figcraft.connect.json</c> v1 format.</summary>
    public static string GenerateCodeConnectJson(IEnumerable<DesignComponentBinding> bindings)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        var sorted = bindings.OrderBy(static b => b.Component, StringComparer.Ordinal).ToArray();

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, IndentedUtf8Json))
        {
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

        return System.Text.Encoding.UTF8.GetString(buffer.ToArray()).Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";
    }

    /// <summary>Component namespace prefixes permitted for runtime dynamic screen composition.</summary>
    public static readonly string[] RuntimeAllowedComponentPrefixes =
    [
        "Control/",
        "Data/",
        "Display/",
    ];

    /// <summary>Canonical <c>IcSemantic</c> design token names exported by <c>figcraft_tokens.g.dart</c>.</summary>
    public static readonly IReadOnlySet<string> IcSemanticTokens = new HashSet<string>(StringComparer.Ordinal)
    {
        "surfacePage",
        "surfaceSunk",
        "surfaceCard",
        "surfaceElevated",
        "surfaceInk",
        "surfaceChrome",
        "surfaceTitleBarFocused",
        "surfaceTitleBarBlurred",
        "inkStrong",
        "inkBody",
        "inkMuted",
        "inkSubtle",
        "inkOnInk",
        "inkOnAccent",
        "borderHairline",
        "borderInput",
        "borderStrong",
        "borderSpecular",
        "borderChrome",
        "accentPrimary",
        "accentHover",
        "accentCopy",
        "statusDone",
        "statusDoneBg",
        "statusWorking",
        "statusWorkingBg",
        "statusError",
        "statusErrorBg",
        "statusIdle",
        "chartContext",
        "accentTint",
        "accentRing",
        "overlayHover",
        "overlaySelected",
        "accentOnInk",
        "windowFocusHalo",
        "statusNeedsYou",
        "statusNeedsYouBg",
        "surfaceBubbleMine",
        "inkOnBubbleMine",
        "overlayBarHover",
    };

    private static readonly Lazy<IReadOnlySet<string>> DefaultRuntimeAllowedComponents = new(() => BuildRuntimeAllowList(DiscoverWithKit()));

    /// <summary>Returns the runtime allow-list of <c>Control/*</c>, <c>Data/*</c>, and <c>Display/*</c> component names from <see cref="Kit"/>.</summary>
    public static IReadOnlySet<string> RuntimeAllowedComponents => DefaultRuntimeAllowedComponents.Value;

    /// <summary>Builds a runtime allow-list of <c>Control/*</c>, <c>Data/*</c>, and <c>Display/*</c> component names from <see cref="Kit"/> plus <paramref name="extraRoots"/>.</summary>
    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "DesignComponentCatalog inspects explicitly passed UI Kit contract root types whose public methods are preserved.")]
    public static IReadOnlySet<string> GetRuntimeAllowList(params Type[] extraRoots)
        => extraRoots.Length == 0
            ? RuntimeAllowedComponents
            : BuildRuntimeAllowList(DiscoverWithKit(extraRoots));

    /// <summary>Returns true when <paramref name="component"/> is in the runtime <c>Control/*</c>, <c>Data/*</c>, or <c>Display/*</c> allow-list.</summary>
    public static bool IsRuntimeComponentAllowed(string? component, IReadOnlySet<string>? allowList = null)
    {
        if (string.IsNullOrWhiteSpace(component))
        {
            return false;
        }

        var trimmed = component.Trim();
        if (!HasAllowedRuntimePrefix(trimmed))
        {
            return false;
        }

        var set = allowList ?? RuntimeAllowedComponents;
        return set.Contains(trimmed);
    }

    /// <summary>Returns true when <paramref name="token"/> is a valid <c>IcSemantic</c> design token (with or without the <c>IcSemantic.</c> prefix).</summary>
    public static bool IsSemanticTokenAllowed(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        var normalized = token.Trim();
        const string prefix = "IcSemantic.";
        if (normalized.StartsWith(prefix, StringComparison.Ordinal))
        {
            normalized = normalized[prefix.Length..];
        }

        return IcSemanticTokens.Contains(normalized);
    }

    private static bool HasAllowedRuntimePrefix(string component)
    {
        foreach (var prefix in RuntimeAllowedComponentPrefixes)
        {
            if (component.StartsWith(prefix, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static HashSet<string> BuildRuntimeAllowList(IEnumerable<DesignComponentBinding> bindings)
    {
        var allowed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var binding in bindings)
        {
            if (HasAllowedRuntimePrefix(binding.Component))
            {
                allowed.Add(binding.Component);
            }
        }

        return allowed;
    }
}
