namespace DigitalBrain.Architecture.Tests.Unit;

// AES-GCM has one owner, DigitalBrain.Cryptography.Aead: a sealer elsewhere uses it rather than hand-writing the cipher.
public sealed class OneAeadFacts
{
    [Fact]
    public void Only_Aead_constructs_AesGcm()
    {
        var aead = Path.Combine(Repository.Root, "src", "DigitalBrain", "Cryptography", "Aead.cs");
        var offenders = Repository.SourceFiles(Path.Combine(Repository.Root, "src"), "*.cs")
            .Where(file => !string.Equals(Path.GetFullPath(file), Path.GetFullPath(aead), StringComparison.OrdinalIgnoreCase))
            .Where(file => File.ReadAllText(file).Contains("new AesGcm(", StringComparison.Ordinal))
            .Select(file => Path.GetRelativePath(Repository.Root, file))
            .ToList();
        Assert.Empty(offenders);
        Assert.Contains("new AesGcm(", File.ReadAllText(aead), StringComparison.Ordinal);
    }
}
