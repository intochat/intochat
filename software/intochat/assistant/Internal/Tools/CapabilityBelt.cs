using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Models;
using Microsoft.Extensions.AI;

namespace IntoChat.Software.Assistant.Internal.Tools;

internal sealed class CapabilityBelt
{
    public const int DefaultMaxLocalSlots = 12;

    private readonly List<AITool> _registered = [];

    public void Register(AITool tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        _registered.Add(tool);
    }

    public IList<AITool> SelectForTurn(AgentTurnAuthority authority, int maxLocalSlots = DefaultMaxLocalSlots)
    {
        if (!authority.AllowsHostFilesystem)
        {
            return [];
        }

        if (_registered.Count <= maxLocalSlots)
        {
            return [.. _registered];
        }

        var selected = new List<AITool>(maxLocalSlots + 1);
        for (var i = 0; i < maxLocalSlots; i++)
        {
            selected.Add(_registered[i]);
        }

        return selected;
    }
}
