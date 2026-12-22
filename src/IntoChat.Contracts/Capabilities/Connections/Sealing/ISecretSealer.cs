using IntoChat.Access;
using IntoChat.Capabilities.Secrets;

namespace IntoChat.Capabilities.Connections.Sealing;

[Internal]
public interface ISecretSealer
{
    SealedSecret Seal(string name, string plaintext);
    string Open(SealedSecret secret);
}
