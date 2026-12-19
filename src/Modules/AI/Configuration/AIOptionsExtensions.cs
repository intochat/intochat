using IntoChat.OS.Modules.AI.Models;

namespace IntoChat.OS.Modules.AI;

public static class AIOptionsExtensions
{
    public static AIOptions WithModel(this AIOptions options, ModelCard card)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(card);
        var id = card.Id.Value;
        if (IsSystemOne(card))
        {
            AddUnique(options.Hosting.SystemOnes, id);
        }
        else if (card.Can.HasFlag(Abilities.Text))
        {
            AddUnique(options.Hosting.Llms, id);
        }

        if (card.Can.HasFlag(Abilities.Embed))
        {
            AddUnique(options.Hosting.Embeddings, id);
        }

        return options;
    }

    public static AIOptions WithRole(this AIOptions options, ModelRole role, ModelCard card, Where map = Where.Cloud)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(card);
        options.WithModel(card);
        TargetMap(options, map)[role] = card.Id.Value;
        return options;
    }

    public static AIOptions WithoutRole(this AIOptions options, ModelRole role, Where map = Where.Cloud)
    {
        ArgumentNullException.ThrowIfNull(options);
        TargetMap(options, map).Remove(role);
        return options;
    }

    public static AIOptions WithModelEndpoint(this AIOptions options, AiProvider provider, Uri endpoint)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(endpoint);
        if (!endpoint.IsAbsoluteUri || endpoint.Scheme is not ("http" or "https"))
        {
            throw new ArgumentException("A model endpoint must be an absolute HTTP(S) URI.", nameof(endpoint));
        }
        options.Provider(provider).Endpoint = endpoint.OriginalString;
        return options;
    }

    public static AIOptions WithoutLocalModels(this AIOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Hosting.Llms.RemoveAll(static id => KnownModels.Find(id)?.Where == Where.Device);
        options.Hosting.Embeddings.RemoveAll(static id => KnownModels.Find(id)?.Where == Where.Device);
        options.Hosting.SystemOnes.RemoveAll(static id => KnownModels.Find(id)?.Where == Where.Device);
        RemoveDeviceRoles(options.Roles.Device);
        RemoveDeviceRoles(options.Roles.Cloud);
        return options;
    }

    internal static bool IsSystemOne(ModelCard card)
        => card.Provider == AiProvider.TypeSafe || card.Id == KnownModels.LocalJev.Id;

    private static void AddUnique(List<string> list, string id)
    {
        if (!list.Contains(id, StringComparer.OrdinalIgnoreCase))
        {
            list.Add(id);
        }
    }

    private static Dictionary<ModelRole, string> TargetMap(AIOptions options, Where map)
        => map == Where.Device ? options.Roles.Device : options.Roles.Cloud;

    private static void RemoveDeviceRoles(Dictionary<ModelRole, string> roles)
    {
        foreach (var role in roles.Keys.ToArray())
        {
            if (KnownModels.Find(roles[role])?.Where == Where.Device)
            {
                roles.Remove(role);
            }
        }
    }
}
