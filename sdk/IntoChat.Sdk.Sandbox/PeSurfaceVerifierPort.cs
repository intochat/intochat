namespace IntoChat.Sdk.Sandbox;

public static class PeSurfaceVerifierPort
{
    public static Func<byte[], IReadOnlyList<string>>? Verifier { get; set; }

    public static IReadOnlyList<string> VerifyAdmittedSurfaceAndNoPInvoke(byte[] peBytes)
        => Verifier is { } verify ? verify(peBytes) : [];
}
