using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Tools;
using IntoChat.Host.Configuration;
using IntoChat.Capabilities.Identity;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;

namespace IntoChat.Aspire.Hosting;

internal static class AuthPosture
{
    private const string Key = AuthKeys.Posture;
    private const string PasswordParameterName = "intochat-os-bootstrap-password";

    public static string? Declared(IDistributedApplicationBuilder builder)
        => builder.Configuration[Key] ?? (builder.ExecutionContext.IsRunMode ? "Open" : null);

    public static ISoftwareResourceProjection? Provision(IDistributedApplicationBuilder builder)
    {
        var posture = Declared(builder);
        var username = builder.Configuration[AuthKeys.Username];
        var password = builder.Configuration[AuthKeys.Password];
        if (string.IsNullOrEmpty(username) != string.IsNullOrEmpty(password))
        {
            throw new InvalidOperationException("A Basic bootstrap credential needs both IntoChatOS:Auth:Username and IntoChatOS:Auth:Password, or neither.");
        }

        if (posture is null)
        {
            return null;
        }

        ParameterResource? parameter = null;
        if (!string.IsNullOrEmpty(password))
        {
            parameter = builder.Resources.OfType<ParameterResource>().SingleOrDefault(resource => resource.Name == PasswordParameterName);
            if (parameter is not null && !parameter.Secret)
            {
                throw new InvalidOperationException("The bootstrap password parameter must be secret.");
            }

            parameter ??= builder.AddParameter(PasswordParameterName, password, publishValueAsDefault: false, secret: true).Resource;
        }

        return new Projection(posture, username, parameter, builder.ExecutionContext.IsRunMode);
    }

    private sealed class Projection(string posture, string? username, ParameterResource? password, bool runMode) : ISoftwareResourceProjection
    {
        public void Apply<TResource>(IResourceBuilder<TResource> builder) where TResource : IResourceWithEnvironment, IResourceWithEndpoints
        {
            builder.WithEnvironment(SoftwareConfiguration.EnvironmentName(Key), posture);
            builder.WithEnvironment(context => context.EnvironmentVariables.TryAdd(
                SoftwareConfiguration.EnvironmentName(CallerAuthOptions.SectionName + ":TrustLoopbackAgents"),
                runMode ? "true" : "false"));
            if (runMode)
            {
                builder.WithEnvironment(context => context.EnvironmentVariables.TryAdd(
                    SoftwareConfiguration.EnvironmentName(IntoChatOSNames.TopologyKey),
                    IntoChatOSNames.TopologyLocal));
            }

            if (password is not null)
            {
                builder.WithEnvironment(SoftwareConfiguration.EnvironmentName(AuthKeys.Username), username);
                builder.WithEnvironment(context => context.EnvironmentVariables[SoftwareConfiguration.EnvironmentName(AuthKeys.Password)] = password);
            }
        }
    }
}
