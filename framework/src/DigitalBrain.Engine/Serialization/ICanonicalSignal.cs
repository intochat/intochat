using System.Security.Cryptography;

namespace DigitalBrain.Engine.Serialization;

public interface ICanonicalSignal
{
    void WriteCanonical(IncrementalHash hasher);
}
