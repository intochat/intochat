namespace IntoChat.Modules.Apps.Scripts;

public interface IDefaultBehaviorSeeder
{
    Task EnsureMountedAsync(
        IBehaviorHost host,
        CancellationToken ct = default,
        Func<string, IntoChat.Modules.Behaviors.ISkill?>? skillResolver = null);

    Task<string[]> GetMountedSpecialistHandlesAsync(
        IBehaviorHost host,
        CancellationToken ct = default)
        => Task.FromResult<string[]>([]);
}
