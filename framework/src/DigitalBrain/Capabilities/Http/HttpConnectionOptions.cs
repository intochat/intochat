namespace DigitalBrain.Capabilities.Http;

public sealed record HttpConnectionOptions(IReadOnlyList<string> AllowedHosts);
