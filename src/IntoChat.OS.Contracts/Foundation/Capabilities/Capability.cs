namespace DigitalBrain.Capabilities;

public static class Capability
{
    public static class Compute
    {
        public const string V1Id = "compute@1";

        public static CapabilityId V1 { get; } = CapabilityId.Parse(V1Id);
    }

    public static class Connections
    {
        public const string V1Id = "connections@1";

        public static CapabilityId V1 { get; } = CapabilityId.Parse(V1Id);
    }

    public static class Storage
    {
        public const string V1Id = "storage@1";

        public static CapabilityId V1 { get; } = CapabilityId.Parse(V1Id);
    }

    public static class Secrets
    {
        public const string V1Id = "secrets@1";

        public static CapabilityId V1 { get; } = CapabilityId.Parse(V1Id);
    }

    public static class Identity
    {
        public const string V1Id = "identity@1";

        public static CapabilityId V1 { get; } = CapabilityId.Parse(V1Id);
    }

    public static class Http
    {
        public const string V1Id = "http@1";

        public static CapabilityId V1 { get; } = CapabilityId.Parse(V1Id);
    }

    public static class Tools
    {
        public const string V1Id = "tool@1";

        public static CapabilityId V1 { get; } = CapabilityId.Parse(V1Id);
    }
}
