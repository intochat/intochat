using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Access;

namespace DigitalBrain.Capabilities.Connections.Sealing;

[Internal]
public interface ISecretSealer
{
    SealedSecret Seal(string name, string plaintext);
    string Open(SealedSecret secret);
}
