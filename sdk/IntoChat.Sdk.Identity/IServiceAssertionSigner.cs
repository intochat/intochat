using IntoChat.Sdk.Identity.Access;
using IntoChat.Access;
using IntoChat.Sdk.Identity.Friends;

namespace IntoChat.Sdk.Identity;

[Internal]
public interface IServiceAssertionSigner
{
    bool IsConfigured { get; }

    Uri? ServiceUri { get; }

    string Sign(string brainId, string purpose, string method, string pathAndQuery, ReadOnlySpan<byte> body);
}
