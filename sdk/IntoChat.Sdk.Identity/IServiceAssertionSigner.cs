using IntoChat.Access;

namespace IntoChat.Capabilities.Identity;

[Internal]
public interface IServiceAssertionSigner
{
    bool IsConfigured { get; }

    Uri? ServiceUri { get; }

    string Sign(string brainId, string purpose, string method, string pathAndQuery, ReadOnlySpan<byte> body);
}
