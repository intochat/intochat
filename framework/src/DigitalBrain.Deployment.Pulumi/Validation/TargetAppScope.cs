namespace DigitalBrain.Deployment.Pulumi;

/// <summary>
/// Controls which container roles may receive a setting, secret, or integration binding.
/// </summary>
public enum TargetAppScope
{
    /// <summary>
    /// Restricted to primary application, sandbox, or devbox container roles (never control-plane hosts).
    /// </summary>
    AppOnly = 0,

    /// <summary>
    /// Restricted to control-plane container roles (never primary application, sandbox, or devbox hosts).
    /// </summary>
    ControlPlaneOnly = 1,

    /// <summary>
    /// Allowed in both primary application and control-plane container roles.
    /// </summary>
    Shared = 2,
}
