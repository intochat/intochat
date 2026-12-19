using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using IntoChat.OS.Host.Configuration;

namespace IntoChat.OS.Aspire.Hosting;

internal static class MasterKey
{
    internal const string ParameterName = "intochat-os-master-key";

    public static IntoChatOSModuleProjection Provision(IDistributedApplicationBuilder builder, string brainName)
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

    private sealed class Projection(IResourceBuilder<ParameterResource> masterKey) : IntoChatOSModuleProjection
    {
        public override void Apply<TResource>(IResourceBuilder<TResource> builder)
            => builder.WithEnvironment(IntoChatOSNames.MasterKeyEnvironmentVariable, masterKey);
    }
}
