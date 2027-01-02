using System.Security.Cryptography;
using IntoChat.Client;
using IntoChat.Boot.Contracts;
using IntoChat.Host.Configuration;
using IntoChat.Sdk.Cloud.Boot;

namespace IntoChat.Tests.Unit.Cli;

[CollectionDefinition(nameof(BrainPresenceTargetFacts), DisableParallelization = true)]
public sealed class BrainPresenceTargetCollection;

// Brain reads its proof from the process environment, so this fact sets the kernel's home variable process-wide and runs alone.
[Collection(nameof(BrainPresenceTargetFacts))]
public sealed class BrainPresenceTargetFacts
{
    [Fact]
    public void ARemoteBrain_DiscoversNoProof_WhileALocalOneDoes()
    {
        var home = Path.Combine(Path.GetTempPath(), "intochat-brain-presence-" + Guid.NewGuid().ToString("N"));
        var variable = CliProof.Variable(IntoChatOSNames.HomeKey);
        var previous = Environment.GetEnvironmentVariable(variable);
        try
        {
            var path = PresenceFile.Under(home);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, RandomNumberGenerator.GetBytes(PresenceProof.SecretByteCount));
            Environment.SetEnvironmentVariable(variable, home);

            // A discovered token aimed at another machine would be refused by NeuronsEdge; the remote Brain discovers none.
            using var remote = new Brain("facts", new Uri("https://os.example"), "owner");
            Assert.Throws<ArgumentException>(() => new Brain("facts", new Uri("https://os.example"), "owner",
                CliProof.From(name => name == variable ? home : null, new Uri(CliProof.DefaultBase))));
            using var local = new Brain("facts", new Uri("http://127.0.0.1:9"), "owner");
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, previous);
            if (Directory.Exists(home)) { Directory.Delete(home, recursive: true); }
        }
    }
}
