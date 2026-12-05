namespace DigitalBrain.Deployment.Pulumi;

/// <summary>
/// Controls which container roles may receive a setting, secret, or integration binding.
/// </summary>
public enum TargetAppScope
{
    /// <summary>
    /// Restricted to primary application kernel container roles (never control-plane, sandbox, or devbox hosts).
    /// </summary>
    AppOnly = 0,

    /// <summary>
    /// Restricted to control-plane container roles (never primary application, sandbox, or devbox hosts).
    /// </summary>
    ControlPlaneOnly = 1,

    /// <summary>
    /// Allowed across scoped container roles.
    /// </summary>
    Shared = 2,

    /// <summary>
    /// Restricted to isolated sandbox execution container roles.
    /// </summary>
    SandboxOnly = 3,

    /// <summary>
    /// Restricted to DevBox workspace execution container roles.
    /// </summary>
    DevBoxOnly = 4,
}
