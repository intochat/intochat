using DigitalBrain.Access;

namespace IntoChat.OS.Modules.Apps;

[DigitalBrain.Neurons.Neuron("os.skill-overlays"), OwnerSurface]
public sealed class SkillOverlayNeuron : DigitalBrain.Neurons.Neuron<SkillOverlayState>, ISkillOverlayStore
{
    public Task<SkillOverlayState> Read()
    {
        RequireSameBrain();
        return Task.FromResult(State);
    }

    public async Task<SkillPatch> SavePatch(SkillPatch patch)
    {
        RequireSameBrain();
        ArgumentNullException.ThrowIfNull(patch);
        ArgumentException.ThrowIfNullOrWhiteSpace(patch.PatchId);
        ArgumentException.ThrowIfNullOrWhiteSpace(patch.BaseSkillId);

        var normalized = patch with
        {
            PatchId = patch.PatchId.Trim(),
            BaseSkillId = patch.BaseSkillId.Trim(),
            Title = patch.Title?.Trim() ?? string.Empty,
            Visibility = Enum.IsDefined(patch.Visibility) ? patch.Visibility : SkillVisibility.Private,
        };

        var existing = State.Patches ?? [];
        var updated = new List<SkillPatch>(existing.Length + 1);
        var replaced = false;
        foreach (var item in existing)
        {
            if (string.Equals(item.PatchId, normalized.PatchId, StringComparison.Ordinal))
            {
                updated.Add(normalized);
                replaced = true;
            }
            else
            {
                updated.Add(item);
            }
        }

        if (!replaced)
        {
            updated.Add(normalized);
        }

        var next = State with { Patches = [.. updated] };
        await Save(next, new SkillOverlaysChanged(next.Patches.Length));
        return normalized;
    }

    public async Task<bool> RemovePatch(string patchId)
    {
        RequireSameBrain();
        if (string.IsNullOrWhiteSpace(patchId))
        {
            return false;
        }

        var normalizedId = patchId.Trim();
        var existing = State.Patches ?? [];
        var remaining = new List<SkillPatch>(existing.Length);
        var removed = false;
        foreach (var item in existing)
        {
            if (string.Equals(item.PatchId, normalizedId, StringComparison.Ordinal))
            {
                removed = true;
            }
            else
            {
                remaining.Add(item);
            }
        }

        if (!removed)
        {
            return false;
        }

        var next = State with { Patches = [.. remaining] };
        await Save(next, new SkillOverlaysChanged(next.Patches.Length));
        return true;
    }
}
