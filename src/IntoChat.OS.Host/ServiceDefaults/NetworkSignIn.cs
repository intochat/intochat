using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Host.ServiceDefaults;

public static class NetworkSignIn
{
    public const string UsernameKey = "IntoChatOS:Auth:Username";
    public const string PasswordKey = "IntoChatOS:Auth:Password";

    public sealed record Verdict(bool Starts, bool OpenRegistration, string? Refusal);

    public static IReadOnlyList<string> Exposed(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var exposed = OpenPostureLoopback.NonLoopbackConfigured(configuration).ToList();
        if (BindPolicy.From(configuration).HasNonLoopback) { exposed.Add($"{BindPolicy.BindKey} beyond loopback"); }
        return exposed;
    }

    public static Verdict Decide(IReadOnlyList<string> exposed, bool signInModule, bool builtInPasswordEndpoints, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(exposed);
        ArgumentNullException.ThrowIfNull(configuration);
        if (exposed.Count == 0 || signInModule) { return new(true, builtInPasswordEndpoints && exposed.Count == 0, null); }
        if (HasBootstrapCredential(configuration) || configuration.GetValue(OpenPostureLoopback.AllowOpenOnNetworkKey, false)) { return new(true, false, null); }
        return new(false, false,
            "This kernel listens beyond loopback (" + string.Join(", ", exposed) + ") and no sign-in module is present, so nothing decides who may use it. "
            + $"Configure the bootstrap credential ({UsernameKey} and {PasswordKey}) for a single owner, "
            + $"or set {OpenPostureLoopback.AllowOpenOnNetworkKey}=true to accept network exposure without one. To stay local, bind 127.0.0.1/localhost.");
    }

    public static bool HasBootstrapCredential(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return !string.IsNullOrEmpty(configuration[UsernameKey]) && !string.IsNullOrEmpty(configuration[PasswordKey]);
    }
}
