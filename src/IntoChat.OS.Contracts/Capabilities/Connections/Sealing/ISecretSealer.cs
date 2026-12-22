using IntoChat.OS.Access;
using IntoChat.OS.Capabilities.Secrets;

namespace IntoChat.OS.Capabilities.Connections.Sealing;

[Internal]
public interface ISecretSealer
{
    SealedSecret Seal(string name, string plaintext);
    string Open(SealedSecret secret);
}
