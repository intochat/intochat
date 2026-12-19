namespace IntoChat.OS.Modules.Apps;

public interface ICapabilitySatisfaction
{
    Task<bool> Satisfied(string brain, string capability, CancellationToken ct);
}
