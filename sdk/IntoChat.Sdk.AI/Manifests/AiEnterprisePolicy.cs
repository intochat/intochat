namespace IntoChat.Sdk.AI.Manifests;

/// <summary>
/// Configurable runtime enterprise allowlist (<c>IntoChatOS:AI:EnterprisePolicy</c>).
/// Open-source and community builds leave this inactive by default so uncensored and abliterated
/// local models remain available out of the box.
/// </summary>
public sealed class AiEnterprisePolicy
{
    public bool Enabled { get; set; }
    public bool PreferApacheOnly { get; set; }
    public bool DisallowUncensoredModels { get; set; }
    public string[] AllowedProviders { get; set; } = [];
    public string[] AllowedModels { get; set; } = [];
    public string[] AllowedCommands { get; set; } = [];

    public bool IsActive =>
        Enabled
        || PreferApacheOnly
        || DisallowUncensoredModels
        || AllowedProviders is { Length: > 0 }
        || AllowedModels is { Length: > 0 }
        || AllowedCommands is { Length: > 0 };

    public static bool IsLicensePermissiveEnterprise(string? spdx)
        => string.Equals(spdx, "MIT", StringComparison.OrdinalIgnoreCase)
            || string.Equals(spdx, "Apache-2.0", StringComparison.OrdinalIgnoreCase)
            || string.Equals(spdx, "BSD-3-Clause", StringComparison.OrdinalIgnoreCase);

    public bool IsProviderAllowed(string? providerOrRuntimeId)
    {
        if (AllowedProviders is not { Length: > 0 })
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(providerOrRuntimeId))
        {
            return false;
        }

        return MatchesAny(providerOrRuntimeId.Trim(), AllowedProviders);
    }

    public bool IsModelAllowed(ModelManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);

        if (DisallowUncensoredModels && manifest.IsUncensored)
        {
            return false;
        }

        if (PreferApacheOnly && !IsLicensePermissiveEnterprise(manifest.LicenseSpdx))
        {
            return false;
        }

        if (!IsProviderAllowed(manifest.PreferredRuntime.Value))
        {
            return false;
        }

        if (AllowedModels is { Length: > 0 } && !MatchesAny(manifest.Id.Value, AllowedModels))
        {
            return false;
        }

        return true;
    }

    public bool IsModelCardAllowed(ModelCard card)
    {
        ArgumentNullException.ThrowIfNull(card);

        if (OfficialModelCatalog.Find(card.Id.Value) is { } manifest)
        {
            return IsModelAllowed(manifest);
        }

        if (DisallowUncensoredModels && card.IsUncensored)
        {
            return false;
        }

        if (PreferApacheOnly && !IsLicensePermissiveEnterprise(card.LicenseSpdx))
        {
            return false;
        }

        if (!IsProviderAllowed(card.Provider.ToString()))
        {
            return false;
        }

        if (AllowedModels is { Length: > 0 } && !MatchesAny(card.Id.Value, AllowedModels))
        {
            return false;
        }

        return true;
    }

    public bool IsModelIdAllowed(string? modelId, ModelCard? card = null, ModelManifest? manifest = null)
    {
        if (!IsActive || string.IsNullOrWhiteSpace(modelId))
        {
            return true;
        }

        var trimmed = modelId.Trim();
        var effectiveManifest = manifest ?? OfficialModelCatalog.Find(trimmed);
        if (effectiveManifest is not null)
        {
            return IsModelAllowed(effectiveManifest);
        }

        if (card is not null)
        {
            return IsModelCardAllowed(card);
        }

        if (DisallowUncensoredModels
            && (trimmed.Contains("uncensored", StringComparison.OrdinalIgnoreCase)
                || trimmed.Contains("abliterated", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        if (PreferApacheOnly && trimmed.Contains("lfm3", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (AllowedModels is { Length: > 0 } && !MatchesAny(trimmed, AllowedModels))
        {
            return false;
        }

        return true;
    }

    public bool IsCommandAllowed(string? toolName, string? command = null)
    {
        if (AllowedCommands is not { Length: > 0 })
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(toolName) && MatchesAny(toolName.Trim(), AllowedCommands))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(command))
        {
            var firstToken = command.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)[0];
            if (MatchesAny(firstToken, AllowedCommands))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MatchesAny(string value, string[] patterns)
    {
        foreach (var raw in patterns)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var pattern = raw.Trim();
            if (pattern == "*")
            {
                return true;
            }

            if (pattern.EndsWith('*'))
            {
                var prefix = pattern[..^1];
                if (value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            else if (string.Equals(value, pattern, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
