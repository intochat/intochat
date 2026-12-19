using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text.Json;
using Aspire.Hosting;
using Aspire.Hosting.Eventing;
using Aspire.Hosting.Lifecycle;
using IntoChat.OS.Boot.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Flutter.Aspire.Hosting;

internal static class PresenceDefinesWriter
{
    internal static string MintPresenceToken()
        => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(PresenceProof.SecretByteCount));

    internal static string WritePresenceDefinesArg(IDistributedApplicationBuilder appHost, string presenceToken)
    {
        var directory = Directory.CreateTempSubdirectory("intochat-os-presence-").FullName;
        RegisterTempDirectoryCleanup(appHost, directory);
        var path = Path.Combine(directory, "presence-defines.json");
        var create = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
        {
            create.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using var stream = new FileStream(path, create);
        JsonSerializer.Serialize(stream, new Dictionary<string, string> { [ShellHostingExtensions.PresenceDefineName] = presenceToken });
        return ShellHostingExtensions.PresenceDefinesArgPrefix + path;
    }

    internal static void RegisterTempDirectoryCleanup(IDistributedApplicationBuilder builder, string directory)
    {
        if (!builder.Services.Any(static d => d.ServiceType == typeof(ShellTempDirectoryRegistry)))
        {
            builder.Services.AddSingleton<ShellTempDirectoryRegistry>();
            builder.Services.AddSingleton<IDistributedApplicationEventingSubscriber>(static sp => sp.GetRequiredService<ShellTempDirectoryRegistry>());
        }

        builder.Eventing.Subscribe<BeforeStartEvent>((evt, _) =>
        {
            evt.Services.GetRequiredService<ShellTempDirectoryRegistry>().Track(directory);
            return Task.CompletedTask;
        });
    }
}
