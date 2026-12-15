using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Access;

namespace DigitalBrain.Capabilities.Connections.Sealing;

// Seals and opens secrets inside a ConnectionNeuron activation without going over a grain call.
[Internal]
public interface ISecretSealer
{
    SealedSecret Seal(string name, string plaintext);
    string Open(SealedSecret secret);
}
