using System.Collections.Frozen;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IntoChat.OS.Modules.AI.Inference;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Models;

/// <summary>
/// Pure, AOT-safe lookup tables and stateless normalization helpers for <see cref="ModelDecisionPolicy"/>.
/// </summary>
internal static class ModelPolicyTables
{
    internal static readonly FrozenDictionary<AiProvider, string> DefaultCloudEndpoints =
        new Dictionary<AiProvider, string>
        {
            [AiProvider.OpenAI] = "https://api.openai.com/v1",
            [AiProvider.Anthropic] = "https://api.anthropic.com",
            [AiProvider.Google] = "https://generativelanguage.googleapis.com/v1beta/openai/",
            [AiProvider.XAI] = "https://api.x.ai/v1",
            [AiProvider.OpenRouter] = "https://openrouter.ai/api/v1",
        }.ToFrozenDictionary();

    internal static readonly FrozenDictionary<AiProvider, string> LocalUnavailableReasons =
        new Dictionary<AiProvider, string>
        {
            [AiProvider.Ollama] = ModelDecisionPolicy.OllamaNotRunningReason,
            [AiProvider.FoundryLocal] = ModelDecisionPolicy.FoundryNotAvailableReason,
            [AiProvider.LlamaCpp] = ModelDecisionPolicy.LlamaCppNotAvailableReason,
        }.ToFrozenDictionary();

    internal static readonly FrozenSet<string> AllowedReasoningValues =
        new[] { "none", "low", "medium", "high", "xhigh" }.ToFrozenSet(StringComparer.Ordinal);

    internal static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    internal static CapabilitySupport SupportFlag(bool? value) => value switch
    {
        null => CapabilitySupport.Unknown,
        true => CapabilitySupport.Supported,
        false => CapabilitySupport.Unsupported,
    };

    internal static string ComputeRevision(ResolvedModel resolved)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(resolved with { Revision = string.Empty }, AiRevisionJson.Default.ResolvedModel))));

    internal static void ValidateRevision(ResolvedModel resolved)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        if (!string.Equals(resolved.Revision, ComputeRevision(resolved), StringComparison.Ordinal))
        {
            throw new ArgumentException("The resolved model configuration does not match its revision.", nameof(resolved));
        }
    }

    internal static ChatOptions CreateOptions(ResolvedModel resolved)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        return new()
        {
            ModelId = resolved.Provider is AiProvider.Host ? null : resolved.Model,
            Reasoning = resolved.Reasoning is null ? null : ToReasoningOptions(resolved.Reasoning),
            MaxOutputTokens = resolved.MaxOutputTokens,
        };
    }

    internal static ReasoningOptions ToReasoningOptions(string value) => new()
    {
        Effort = value switch
        {
            "none" => ReasoningEffort.None,
            "low" => ReasoningEffort.Low,
            "medium" => ReasoningEffort.Medium,
            "high" => ReasoningEffort.High,
            "xhigh" => ReasoningEffort.ExtraHigh,
            _ => throw new ArgumentException("Invalid pinned reasoning effort.", nameof(value)),
        },
    };

    internal static string? NormalizeReasoning(string? value) => value?.ToLowerInvariant() switch
    {
        null => null,
        "none" => "none",
        "low" => "low",
        "medium" => "medium",
        "high" => "high",
        "xhigh" or "extrahigh" or "extra-high" => "xhigh",
        _ => throw new ArgumentException("Reasoning must be none, low, medium, high or xhigh.", nameof(value)),
    };

    internal static AiProvider ParseProvider(string name)
        => Enum.TryParse<AiProvider>(name, ignoreCase: true, out var provider)
            && Enum.IsDefined(provider)
            && provider is not (AiProvider.Host or AiProvider.TypeSafe or AiProvider.Device)
            ? provider
            : throw new ArgumentException(
                $"Unknown chat provider '{name}'. Use OpenAI, Anthropic, Google, XAI, OpenRouter, AzureFoundry, Ollama, FoundryLocal or OpenAICompatible.",
                nameof(name));

    internal static string? NormalizeEndpoint(string? endpoint, AiProvider provider)
    {
        if (provider == AiProvider.AzureFoundry)
        {
            return AzureFoundry.AzureFoundryProviderFactory.NormalizeEndpoint(endpoint).AbsoluteUri;
        }

        endpoint ??= DefaultCloudEndpoints.GetValueOrDefault(provider);
        if (endpoint is null || !Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https") || uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0)
        {
            throw new ArgumentException("Provider endpoints must be absolute HTTP(S) URLs without credentials, query strings or fragments.", nameof(endpoint));
        }

        return uri.AbsoluteUri;
    }

    internal static ModelCard MakeDynamicOllamaCard(string tag)
    {
        var colon = tag.IndexOf(':');
        var family = colon > 0 ? tag[..colon] : tag;
        return new ModelCard(new ModelId(tag), AiProvider.Ollama, family, tag, Where.Device, Abilities.Text | Abilities.Tools, Tier.Balanced);
    }

    internal static string? TryResolveConfiguredOllamaTag(OllamaOptions ollama, ModelCard card)
    {
        if (ollama.Models.TryGetValue(card.Id.Value, out var direct) && !string.IsNullOrWhiteSpace(direct.Model))
        {
            return direct.Model.Trim();
        }

        foreach (var (key, entry) in ollama.Models)
        {
            if (KnownModels.Find(key)?.Id == card.Id && !string.IsNullOrWhiteSpace(entry.Model))
            {
                return entry.Model.Trim();
            }
        }

        return null;
    }

    internal static bool TryFindProfile(AIOptions configuration, string key, out string profileName, out AIModelProfileOptions profile)
    {
        if (configuration.ModelProfiles.TryGetValue(key, out var exact))
        {
            profileName = key;
            profile = exact;
            return true;
        }

        foreach (var entry in configuration.ModelProfiles)
        {
            if (string.Equals(entry.Key, key, StringComparison.OrdinalIgnoreCase))
            {
                profileName = entry.Key;
                profile = entry.Value;
                return true;
            }
        }

        profileName = string.Empty;
        profile = null!;
        return false;
    }
}
