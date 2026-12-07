using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace IntoChat.OS.Modules.AI.Generators;

[Generator(LanguageNames.CSharp)]
public sealed class ModelsGenerator : IIncrementalGenerator
{
    private static readonly DiagnosticDescriptor InvalidCatalog = new(
        id: "ICAI001",
        title: "Invalid models.json catalog",
        messageFormat: "{0}",
        category: "IntoChat.AI",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly HashSet<string> ValidProviders = new(StringComparer.Ordinal)
    {
        "OpenAI", "Anthropic", "Google", "XAI", "Ollama", "FoundryLocal", "OpenRouter", "TypeSafe", "Host", "OpenAICompatible", "SherpaOnnx", "AzureFoundry", "LlamaCpp",
    };

    private static readonly HashSet<string> ValidWheres = new(StringComparer.Ordinal)
    {
        "Device", "Server", "Cloud",
    };

    private static readonly HashSet<string> ValidAbilities = new(StringComparer.Ordinal)
    {
        "None", "Text", "Tools", "Vision", "Reasoning", "StructuredOutput", "Hear", "Speak", "Talk", "Embed", "Image",
    };

    private static readonly HashSet<string> ValidTiers = new(StringComparer.Ordinal)
    {
        "Fast", "Balanced", "Deep",
    };

    private static readonly HashSet<string> ValidRoles = new(StringComparer.Ordinal)
    {
        "Chat", "Think", "Fast", "Hear", "Speak", "Talk", "Embed", "Image",
    };

    private static readonly HashSet<string> AllowedRootKeys = new(StringComparer.Ordinal)
    {
        "version", "defaults", "models",
    };

    private static readonly HashSet<string> AllowedDefaultsKeys = new(StringComparer.Ordinal)
    {
        "device", "cloud",
    };

    private static readonly HashSet<string> AllowedModelKeys = new(StringComparer.Ordinal)
    {
        "id", "member", "provider", "family", "name", "where", "can", "tier", "bytes", "context", "aliases", "price",
    };

    private static readonly HashSet<string> AllowedPriceKeys = new(StringComparer.Ordinal)
    {
        "input", "output", "cached", "reasoning",
    };

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var files = context.AdditionalTextsProvider
            .Where(static file => string.Equals(Path.GetFileName(file.Path), "models.json", StringComparison.OrdinalIgnoreCase))
            .Select(static (file, cancellationToken) => (file.Path, Text: file.GetText(cancellationToken)?.ToString()));

        context.RegisterSourceOutput(files, static (spc, item) => Execute(spc, item.Path, item.Text));
    }

    private static void Execute(SourceProductionContext context, string path, string? text)
    {
        if (text is null)
        {
            Report(context, $"Could not read '{path}'.");
            return;
        }

        XElement root;
        try
        {
            root = ParseJsonRoot(text);
        }
        catch (Exception ex) when (ex is XmlException or FormatException)
        {
            Report(context, $"Malformed models.json ('{path}'): {ex.Message}");
            return;
        }

        if (!string.Equals(JsonType(root), "object", StringComparison.Ordinal))
        {
            Report(context, "models.json root must be a JSON object.");
            return;
        }

        foreach (var el in root.Elements())
        {
            var key = JsonKey(el);
            if (!AllowedRootKeys.Contains(key))
            {
                Report(context, $"Unknown top-level member '{key}' in models.json.");
                return;
            }
        }

        if (!TryGetProperty(root, "version", out var versionVal)
            || !IsJsonType(versionVal, "number")
            || !int.TryParse(versionVal.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var version)
            || version != 1)
        {
            Report(context, "models.json must specify \"version\": 1.");
            return;
        }

        if (!TryGetProperty(root, "models", out var modelsVal) || !IsJsonType(modelsVal, "array"))
        {
            Report(context, "models.json must contain a \"models\" array.");
            return;
        }

        var modelItems = modelsVal.Elements().ToList();
        var entries = new List<ModelEntry>(modelItems.Count);
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenMembers = new HashSet<string>(StringComparer.Ordinal);
        var seenLookupKeys = new Dictionary<string, string>(StringComparer.Ordinal);

        for (var i = 0; i < modelItems.Count; i++)
        {
            var item = modelItems[i];
            if (!IsJsonType(item, "object"))
            {
                Report(context, $"models[{i}] must be a JSON object.");
                return;
            }

            if (!ParseModelEntry(context, i, item, out var entry))
            {
                return;
            }

            if (!seenIds.Add(entry.Id))
            {
                Report(context, $"Duplicate model id '{entry.Id}'.");
                return;
            }

            if (!seenMembers.Add(entry.Member))
            {
                Report(context, $"Duplicate model member '{entry.Member}'.");
                return;
            }

            var idKey = entry.Id.ToLowerInvariant();
            if (seenLookupKeys.TryGetValue(idKey, out var conflictMember) && conflictMember != entry.Member)
            {
                Report(context, $"Model '{entry.Id}' conflicts on lookup key '{idKey}' with '{conflictMember}'.");
                return;
            }
            seenLookupKeys[idKey] = entry.Member;

            foreach (var alias in entry.Aliases)
            {
                var aliasKey = alias.Trim().ToLowerInvariant();
                if (aliasKey.Length == 0) { continue; }
                if (seenLookupKeys.TryGetValue(aliasKey, out var existing) && existing != entry.Member)
                {
                    Report(context, $"Model '{entry.Id}' alias '{alias}' conflicts with '{existing}'.");
                    return;
                }
                seenLookupKeys[aliasKey] = entry.Member;
            }

            entries.Add(entry);
        }

        var deviceDefaults = new List<KeyValuePair<string, string>>();
        var cloudDefaults = new List<KeyValuePair<string, string>>();
        if (TryGetProperty(root, "defaults", out var defaultsVal) && !IsJsonType(defaultsVal, "null"))
        {
            if (!IsJsonType(defaultsVal, "object"))
            {
                Report(context, "models.json \"defaults\" must be an object.");
                return;
            }

            foreach (var el in defaultsVal.Elements())
            {
                var key = JsonKey(el);
                if (!AllowedDefaultsKeys.Contains(key))
                {
                    Report(context, $"Unknown member '{key}' in models.json defaults.");
                    return;
                }
            }

            if (TryGetProperty(defaultsVal, "device", out var deviceVal) && !IsJsonType(deviceVal, "null")
                && !ParseDefaultMap(context, "defaults.device", deviceVal, seenIds, deviceDefaults))
            {
                return;
            }

            if (TryGetProperty(defaultsVal, "cloud", out var cloudVal) && !IsJsonType(cloudVal, "null")
                && !ParseDefaultMap(context, "defaults.cloud", cloudVal, seenIds, cloudDefaults))
            {
                return;
            }
        }

        var source = Emit(entries, deviceDefaults, cloudDefaults);
        context.AddSource("Models.g.cs", SourceText.From(source, Encoding.UTF8));
    }

    private static bool ParseModelEntry(
        SourceProductionContext context,
        int index,
        XElement obj,
        out ModelEntry entry)
    {
        entry = default!;
        var label = TryGetString(obj, "id") ?? TryGetString(obj, "member") ?? $"models[{index}]";

        foreach (var el in obj.Elements())
        {
            var key = JsonKey(el);
            if (!AllowedModelKeys.Contains(key))
            {
                Report(context, $"Unknown member '{key}' on model entry '{label}'.");
                return false;
            }
        }

        if (!RequireNonEmptyString(context, label, obj, "id", out var id)) { return false; }
        if (!RequireNonEmptyString(context, label, obj, "member", out var member)) { return false; }
        if (!IsValidIdentifier(member))
        {
            Report(context, $"Model entry '{label}' has invalid C# identifier member '{member}'.");
            return false;
        }

        if (!RequireEnum(context, label, obj, "provider", ValidProviders, out var provider)) { return false; }
        if (!RequireNonEmptyString(context, label, obj, "family", out var family)) { return false; }
        if (!RequireNonEmptyString(context, label, obj, "name", out var name)) { return false; }
        if (!RequireEnum(context, label, obj, "where", ValidWheres, out var where)) { return false; }
        if (!RequireEnum(context, label, obj, "tier", ValidTiers, out var tier)) { return false; }

        if (!TryGetProperty(obj, "can", out var canVal) || !IsJsonType(canVal, "array") || !canVal.HasElements)
        {
            Report(context, $"Model entry '{label}' must define a non-empty \"can\" array.");
            return false;
        }

        var abilities = new List<string>();
        foreach (var item in canVal.Elements())
        {
            if (!IsJsonType(item, "string") || !ValidAbilities.Contains(item.Value))
            {
                Report(context, $"Model entry '{label}' has invalid ability '{(IsJsonType(item, "string") ? item.Value : JsonType(item))}'.");
                return false;
            }
            abilities.Add(item.Value);
        }

        long? bytes = null;
        if (TryGetProperty(obj, "bytes", out var bytesVal) && !IsJsonType(bytesVal, "null"))
        {
            if (!IsJsonType(bytesVal, "number")
                || !long.TryParse(bytesVal.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedBytes)
                || parsedBytes < 0)
            {
                Report(context, $"Model entry '{label}' has invalid \"bytes\" value.");
                return false;
            }
            bytes = parsedBytes;
        }

        int? contextWindowTokens = null;
        if (TryGetProperty(obj, "context", out var contextVal) && !IsJsonType(contextVal, "null"))
        {
            if (!IsJsonType(contextVal, "number")
                || !int.TryParse(contextVal.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedContext)
                || parsedContext <= 0)
            {
                Report(context, $"Model entry '{label}' has invalid \"context\" value.");
                return false;
            }
            contextWindowTokens = parsedContext;
        }

        var aliases = new List<string>();
        if (TryGetProperty(obj, "aliases", out var aliasesVal) && !IsJsonType(aliasesVal, "null"))
        {
            if (!IsJsonType(aliasesVal, "array"))
            {
                Report(context, $"Model entry '{label}' \"aliases\" must be an array of strings.");
                return false;
            }

            foreach (var item in aliasesVal.Elements())
            {
                if (!IsJsonType(item, "string") || string.IsNullOrWhiteSpace(item.Value))
                {
                    Report(context, $"Model entry '{label}' contains an invalid alias.");
                    return false;
                }
                aliases.Add(item.Value);
            }
        }

        PriceEntry? price = null;
        if (TryGetProperty(obj, "price", out var priceVal) && !IsJsonType(priceVal, "null"))
        {
            if (!IsJsonType(priceVal, "object"))
            {
                Report(context, $"Model entry '{label}' \"price\" must be an object.");
                return false;
            }

            foreach (var el in priceVal.Elements())
            {
                var key = JsonKey(el);
                if (!AllowedPriceKeys.Contains(key))
                {
                    Report(context, $"Unknown member '{key}' in \"price\" on model entry '{label}'.");
                    return false;
                }
            }

            if (!RequireDecimal(context, label, priceVal, "input", out var input)) { return false; }
            if (!RequireDecimal(context, label, priceVal, "output", out var output)) { return false; }
            if (!OptionalDecimal(context, label, priceVal, "cached", out var cached)) { return false; }
            if (!OptionalDecimal(context, label, priceVal, "reasoning", out var reasoning)) { return false; }
            price = new PriceEntry(input, output, cached, reasoning);
        }

        entry = new ModelEntry(id, member, provider, family, name, where, abilities, tier, bytes, contextWindowTokens, aliases, price);
        return true;
    }

    private static bool ParseDefaultMap(
        SourceProductionContext context,
        string section,
        XElement val,
        HashSet<string> knownIds,
        List<KeyValuePair<string, string>> target)
    {
        if (!IsJsonType(val, "object"))
        {
            Report(context, $"models.json \"{section}\" must be an object.");
            return false;
        }

        foreach (var el in val.Elements())
        {
            var roleKey = JsonKey(el);
            if (!ValidRoles.Contains(roleKey))
            {
                Report(context, $"Unknown role '{roleKey}' in models.json {section}.");
                return false;
            }

            if (!IsJsonType(el, "string") || string.IsNullOrWhiteSpace(el.Value))
            {
                Report(context, $"Role '{roleKey}' in models.json {section} must name a model id string.");
                return false;
            }

            var modelId = el.Value;
            if (!knownIds.Contains(modelId))
            {
                Report(context, $"Role '{roleKey}' in models.json {section} references unknown model id '{modelId}'.");
                return false;
            }

            target.Add(new KeyValuePair<string, string>(roleKey, modelId));
        }

        return true;
    }

    private static string Emit(
        List<ModelEntry> entries,
        List<KeyValuePair<string, string>> deviceDefaults,
        List<KeyValuePair<string, string>> cloudDefaults)
    {
        var sb = new StringBuilder(16 * 1024);
        sb.AppendLine("// <auto-generated />");
        sb.AppendLine("#nullable enable");
        sb.AppendLine("using System;");
        sb.AppendLine("using System.Collections.Generic;");
        sb.AppendLine("using System.Collections.Immutable;");
        sb.AppendLine();
        sb.AppendLine("namespace IntoChat.OS.Modules.AI.Models;");
        sb.AppendLine();
        sb.AppendLine("public static partial class KnownModels");
        sb.AppendLine("{");

        foreach (var entry in entries)
        {
            sb.Append("    public static readonly ModelCard ");
            sb.Append(entry.Member);
            sb.Append(" = new(new(");
            sb.Append(Quote(entry.Id));
            sb.Append("), AiProvider.");
            sb.Append(entry.Provider);
            sb.Append(", ");
            sb.Append(Quote(entry.Family));
            sb.Append(", ");
            sb.Append(Quote(entry.Name));
            sb.Append(", Where.");
            sb.Append(entry.Where);
            sb.Append(", ");
            for (var i = 0; i < entry.Can.Count; i++)
            {
                if (i > 0) { sb.Append(" | "); }
                sb.Append("Abilities.");
                sb.Append(entry.Can[i]);
            }
            sb.Append(", Tier.");
            sb.Append(entry.Tier);
            sb.Append(", ");
            if (entry.Price is null)
            {
                sb.Append("null");
            }
            else
            {
                sb.Append("new ModelPrice(");
                sb.Append(FormatDecimal(entry.Price.Input));
                sb.Append(", ");
                sb.Append(FormatDecimal(entry.Price.Output));
                sb.Append(", ");
                sb.Append(entry.Price.Cached.HasValue ? FormatDecimal(entry.Price.Cached.Value) : "null");
                sb.Append(", ");
                sb.Append(entry.Price.Reasoning.HasValue ? FormatDecimal(entry.Price.Reasoning.Value) : "null");
                sb.Append(')');
            }
            sb.Append(", ");
            if (entry.Bytes.HasValue)
            {
                sb.Append(entry.Bytes.Value.ToString(CultureInfo.InvariantCulture));
                sb.Append('L');
            }
            else
            {
                sb.Append("null");
            }
            sb.Append(", ");
            if (entry.ContextWindowTokens.HasValue)
            {
                sb.Append(entry.ContextWindowTokens.Value.ToString(CultureInfo.InvariantCulture));
            }
            else
            {
                sb.Append("null");
            }
            sb.AppendLine(");");
        }

        sb.AppendLine();
        sb.AppendLine("    public static IReadOnlyList<ModelCard> All { get; } =");
        sb.AppendLine("    [");
        foreach (var entry in entries)
        {
            sb.Append("        ");
            sb.Append(entry.Member);
            sb.AppendLine(",");
        }
        sb.AppendLine("    ];");

        sb.AppendLine();
        sb.AppendLine("    public static RoleMap Defaults { get; } = new(");
        sb.Append("        ImmutableDictionary<ModelRole, ModelId>.Empty");
        foreach (var pair in deviceDefaults)
        {
            sb.AppendLine();
            sb.Append("            .Add(ModelRole.");
            sb.Append(pair.Key);
            sb.Append(", new(");
            sb.Append(Quote(pair.Value));
            sb.Append("))");
        }
        sb.AppendLine(",");
        sb.Append("        ImmutableDictionary<ModelRole, ModelId>.Empty");
        foreach (var pair in cloudDefaults)
        {
            sb.AppendLine();
            sb.Append("            .Add(ModelRole.");
            sb.Append(pair.Key);
            sb.Append(", new(");
            sb.Append(Quote(pair.Value));
            sb.Append("))");
        }
        sb.AppendLine(");");

        sb.AppendLine();
        sb.AppendLine("    public static ModelCard? Find(string? idOrAlias)");
        sb.AppendLine("    {");
        sb.AppendLine("        if (string.IsNullOrWhiteSpace(idOrAlias))");
        sb.AppendLine("        {");
        sb.AppendLine("            return null;");
        sb.AppendLine("        }");
        sb.AppendLine();
        sb.AppendLine("        var key = idOrAlias.Trim();");
        sb.AppendLine("        if (key.StartsWith(\"preset:\", StringComparison.OrdinalIgnoreCase))");
        sb.AppendLine("        {");
        sb.AppendLine("            key = key.Substring(\"preset:\".Length).Trim();");
        sb.AppendLine("            if (key.Length == 0)");
        sb.AppendLine("            {");
        sb.AppendLine("                return null;");
        sb.AppendLine("            }");
        sb.AppendLine("        }");
        sb.AppendLine();
        sb.AppendLine("        switch (key)");
        sb.AppendLine("        {");
        foreach (var entry in entries)
        {
            sb.Append("            case ");
            sb.Append(Quote(entry.Id));
            sb.Append(": return ");
            sb.Append(entry.Member);
            sb.AppendLine(";");
        }
        sb.AppendLine("        }");
        sb.AppendLine();
        sb.AppendLine("        return key.ToLowerInvariant() switch");
        sb.AppendLine("        {");
        var emittedLowerKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            var keys = new List<string>(1 + entry.Aliases.Count) { entry.Id.ToLowerInvariant() };
            foreach (var alias in entry.Aliases)
            {
                var lower = alias.Trim().ToLowerInvariant();
                if (lower.Length > 0) { keys.Add(lower); }
            }

            var uniqueForEntry = new List<string>();
            foreach (var k in keys)
            {
                if (emittedLowerKeys.Add(k))
                {
                    uniqueForEntry.Add(k);
                }
            }

            if (uniqueForEntry.Count == 0) { continue; }
            sb.Append("            ");
            for (var i = 0; i < uniqueForEntry.Count; i++)
            {
                if (i > 0) { sb.Append(" or "); }
                sb.Append(Quote(uniqueForEntry[i]));
            }
            sb.Append(" => ");
            sb.Append(entry.Member);
            sb.AppendLine(",");
        }
        sb.AppendLine("            _ => null,");
        sb.AppendLine("        };");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        return sb.ToString();
    }

    private static void Report(SourceProductionContext context, string message)
        => context.ReportDiagnostic(Diagnostic.Create(InvalidCatalog, Location.None, message));

    private static XElement ParseJsonRoot(string text)
    {
        using var reader = JsonReaderWriterFactory.CreateJsonReader(
            Encoding.UTF8.GetBytes(text),
            XmlDictionaryReaderQuotas.Max);
        return XElement.Load(reader);
    }

    private static string JsonKey(XElement el)
        => el.Attribute("item")?.Value ?? XmlConvert.DecodeName(el.Name.LocalName);

    private static string JsonType(XElement el)
        => el.Attribute("type")?.Value ?? "string";

    private static bool IsJsonType(XElement el, string expected)
        => string.Equals(JsonType(el), expected, StringComparison.Ordinal);

    private static bool TryGetProperty(XElement obj, string name, out XElement value)
    {
        foreach (var child in obj.Elements())
        {
            if (string.Equals(JsonKey(child), name, StringComparison.Ordinal))
            {
                value = child;
                return true;
            }
        }
        value = null!;
        return false;
    }

    private static string? TryGetString(XElement obj, string name)
        => TryGetProperty(obj, name, out var v) && IsJsonType(v, "string") ? v.Value : null;

    private static bool RequireNonEmptyString(
        SourceProductionContext context,
        string label,
        XElement obj,
        string name,
        out string value)
    {
        if (!TryGetProperty(obj, name, out var v) || !IsJsonType(v, "string") || string.IsNullOrWhiteSpace(v.Value))
        {
            Report(context, $"Model entry '{label}' is missing required string member '{name}'.");
            value = string.Empty;
            return false;
        }
        value = v.Value;
        return true;
    }

    private static bool RequireEnum(
        SourceProductionContext context,
        string label,
        XElement obj,
        string name,
        HashSet<string> allowed,
        out string value)
    {
        if (!RequireNonEmptyString(context, label, obj, name, out value)) { return false; }
        if (!allowed.Contains(value))
        {
            Report(context, $"Model entry '{label}' has invalid '{name}' value '{value}'.");
            return false;
        }
        return true;
    }

    private static bool RequireDecimal(
        SourceProductionContext context,
        string label,
        XElement obj,
        string name,
        out decimal value)
    {
        if (!TryGetProperty(obj, name, out var v)
            || !IsJsonType(v, "number")
            || !decimal.TryParse(v.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out value)
            || value < 0m)
        {
            Report(context, $"Model entry '{label}' has missing or invalid price.{name}.");
            value = 0m;
            return false;
        }
        return true;
    }

    private static bool OptionalDecimal(
        SourceProductionContext context,
        string label,
        XElement obj,
        string name,
        out decimal? value)
    {
        if (!TryGetProperty(obj, name, out var v) || IsJsonType(v, "null"))
        {
            value = null;
            return true;
        }
        if (!IsJsonType(v, "number")
            || !decimal.TryParse(v.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed)
            || parsed < 0m)
        {
            Report(context, $"Model entry '{label}' has invalid price.{name}.");
            value = null;
            return false;
        }
        value = parsed;
        return true;
    }

    private static bool IsValidIdentifier(string s)
    {
        if (s.Length == 0 || !(char.IsLetter(s[0]) || s[0] == '_')) { return false; }
        for (var i = 1; i < s.Length; i++)
        {
            if (!(char.IsLetterOrDigit(s[i]) || s[i] == '_')) { return false; }
        }
        return true;
    }

    private static string Quote(string s)
    {
        var sb = new StringBuilder(s.Length + 2);
        sb.Append('"');
        for (var i = 0; i < s.Length; i++)
        {
            switch (s[i])
            {
                case '\\': sb.Append("\\\\"); break;
                case '"': sb.Append("\\\""); break;
                case '\r': sb.Append("\\r"); break;
                case '\n': sb.Append("\\n"); break;
                case '\t': sb.Append("\\t"); break;
                default: sb.Append(s[i]); break;
            }
        }
        sb.Append('"');
        return sb.ToString();
    }

    private static string FormatDecimal(decimal value)
        => value.ToString(CultureInfo.InvariantCulture) + "m";

    private sealed class PriceEntry(decimal input, decimal output, decimal? cached, decimal? reasoning)
    {
        public decimal Input { get; } = input;
        public decimal Output { get; } = output;
        public decimal? Cached { get; } = cached;
        public decimal? Reasoning { get; } = reasoning;
    }

    private sealed class ModelEntry(
        string id,
        string member,
        string provider,
        string family,
        string name,
        string where,
        List<string> can,
        string tier,
        long? bytes,
        int? contextWindowTokens,
        List<string> aliases,
        PriceEntry? price)
    {
        public string Id { get; } = id;
        public string Member { get; } = member;
        public string Provider { get; } = provider;
        public string Family { get; } = family;
        public string Name { get; } = name;
        public string Where { get; } = where;
        public List<string> Can { get; } = can;
        public string Tier { get; } = tier;
        public long? Bytes { get; } = bytes;
        public int? ContextWindowTokens { get; } = contextWindowTokens;
        public List<string> Aliases { get; } = aliases;
        public PriceEntry? Price { get; } = price;
    }
}
