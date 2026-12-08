using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using IntoChat.OS.Modules.Devices.Link;

namespace IntoChat.OS.Modules.Devices.Link.Tests.Unit;

public sealed class MachineProofFacts : IDisposable
{
    private static readonly Uri Url = new("https://cloud.example/circle/v1/journal/b1?from=4");
    private static readonly DateTimeOffset Now = new(2026, 10, 25, 12, 0, 0, TimeSpan.Zero);
    private const string Token = "access-token";

    private readonly ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public void Dispose() => key.Dispose();

    private ValueTask<byte[]> Sign(ReadOnlyMemory<byte> data)
        => ValueTask.FromResult(key.SignData(data.Span, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));

    private Task<string> Proof(string method = "POST", string nonce = "n1") => MachineProof.CreateAsync(Sign, method, Url, Token, Now, nonce).AsTask();

    private ProofResult Verify(string proof, string method = "POST", Uri? url = null, string token = Token, TimeSpan? after = null, INonceCache? cache = null)
        => MachineProof.Verify(key.ExportSubjectPublicKeyInfo(), proof, method, url ?? Url, token, Now + (after ?? TimeSpan.FromSeconds(30)), cache ?? new Nonces());

    [Fact]
    public async Task MachineProof_VerifiesCanonicalEs256AndRejectsSkewBindingTamperingReplaysWrongAlgAndGarbage()
    {
        var proof = await Proof();
        Assert.True(Verify(proof).IsValid);
        Assert.True(Verify(MachineProof.Sign(key, "GET", Url, Token, Now), method: "GET").IsValid);
        Assert.True(Verify(await Proof(method: "post"), method: "Post").IsValid);

        var parts = proof.Split('.');
        Assert.Equal("""{"alg":"ES256","typ":"intochat-machine-proof"}""", Encoding.UTF8.GetString(Base64Url.DecodeFromChars(parts[0])));
        var expected = $$"""{"htm":"POST","htu":"{{Url.AbsoluteUri}}","iat":{{Now.ToUnixTimeSeconds()}},"jti":"n1","ath":"{{MachineProof.AccessTokenHash(Token)}}"}""";
        Assert.Equal(expected, Encoding.UTF8.GetString(Base64Url.DecodeFromChars(parts[1])));
        Assert.Equal(64, Base64Url.DecodeFromChars(parts[2]).Length);

        var fingerprint = MachineProof.Fingerprint(key.ExportSubjectPublicKeyInfo());
        Assert.Equal(16, fingerprint.Length);
        Assert.Equal(Base64Url.EncodeToString(SHA256.HashData(key.ExportSubjectPublicKeyInfo()))[..16], fingerprint);

        foreach (var seconds in new[] { 61, -61 })
        {
            Assert.Equal(ProofError.Skew, Verify(proof, after: TimeSpan.FromSeconds(seconds)).Error);
        }
        Assert.Equal(ProofError.Binding, Verify(proof, method: "PUT").Error);
        Assert.Equal(ProofError.Binding, Verify(proof, url: new Uri("https://cloud.example/circle/v1/journal/b1?from=5")).Error);
        Assert.Equal(ProofError.Binding, Verify(proof, token: "stolen").Error);

        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Assert.Equal(ProofError.Signature, MachineProof.Verify(other.ExportSubjectPublicKeyInfo(), proof, "POST", Url, Token, Now, new Nonces()).Error);

        var tamperedPayload = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(parts[1])).Replace("POST", "post", StringComparison.Ordinal);
        Assert.Equal(ProofError.Signature, Verify(parts[0] + "." + Base64Url.EncodeToString(Encoding.UTF8.GetBytes(tamperedPayload)) + "." + parts[2]).Error);

        var cache = new Nonces();
        Assert.True(Verify(proof, cache: cache).IsValid);
        Assert.Equal(ProofError.Replay, Verify(proof, cache: cache).Error);

        foreach (var (alg, typ) in new[] { ("none", MachineProof.Type), ("HS256", MachineProof.Type), ("ES384", MachineProof.Type), ("ES256", "JWT") })
        {
            var header = Base64Url.EncodeToString(Encoding.UTF8.GetBytes($$"""{"alg":"{{alg}}","typ":"{{typ}}"}"""));
            Assert.Equal(ProofError.Algorithm, Verify(header + "." + parts[1] + "." + parts[2]).Error);
            Assert.Equal(ProofError.Algorithm, Verify(header + "." + parts[1] + ".").Error);
        }

        foreach (var bad in new[] { "", "a.b", "!!.??.##" })
        {
            Assert.Equal(ProofError.Malformed, Verify(bad).Error);
        }
    }

    private sealed class Nonces : INonceCache
    {
        private readonly HashSet<string> seen = new(StringComparer.Ordinal);

        public bool TryAdd(string jti, DateTimeOffset expires) => seen.Add(jti);
    }
}
