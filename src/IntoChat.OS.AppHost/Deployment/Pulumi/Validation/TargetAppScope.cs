namespace DigitalBrain.Deployment.Pulumi;

public enum TargetAppScope
{
    AppOnly = 0,
    ControlPlaneOnly = 1,
    Shared = 2,
    SandboxOnly = 3,
    DevBoxOnly = 4,
}
