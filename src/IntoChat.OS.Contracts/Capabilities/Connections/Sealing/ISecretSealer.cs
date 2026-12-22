using IntoChat.OS.Capabilities.Secrets;
using IntoChat.OS.Access;

namespace IntoChat.OS.Capabilities.Connections.Sealing;

[Internal]
public interface ISecretSealer
{
    SealedSecret Seal(string name, string plaintext);
    string Open(SealedSecret secret);
}
