namespace IntoChat.OS.Kernel.Platform;

public sealed record RuntimeObservation(
    int ProtocolVersion,
    string RuntimeVersion,
    string AccountId,
    string BrainId,
    bool Registered,
    string[] Capabilities);
