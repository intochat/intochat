using System.Security.Cryptography;

namespace DigitalBrain.Engine;

public interface ICanonicalSignal
{
    void WriteCanonical(IncrementalHash hasher);
}
