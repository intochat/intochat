using IntoChat.Host.Configuration;

namespace IntoChat.Aspire.Hosting;

internal static class MasterKey
{
    internal const string ParameterName = "intochat-os-master-key";

    public static ISoftwareResourceProjection Provision(IDistributedApplicationBuilder builder, string brainName)
    {
        var scopedName = $"{brainName}-{ParameterName}";
        var effectiveName = builder.Configuration[$"Parameters:{scopedName}"] is null
            && builder.Configuration[$"Parameters:{ParameterName}"] is not null
            ? ParameterName
            : scopedName;
        var parameter = builder.ExecutionContext.IsRunMode
            ? builder.AddParameter(effectiveName, new GenerateParameterDefault { MinLength = 32 }, secret: true, persist: true)
            : builder.AddParameter(effectiveName, secret: true);
        return new Projection(parameter);
    }

    private sealed class Projection(IResourceBuilder<ParameterResource> masterKey) : ISoftwareResourceProjection
    {
        public void Apply<TResource>(IResourceBuilder<TResource> builder) where TResource : IResourceWithEnvironment, IResourceWithEndpoints
            => builder.WithEnvironment(IntoChatOSNames.MasterKeyEnvironmentVariable, masterKey);
    }
}
