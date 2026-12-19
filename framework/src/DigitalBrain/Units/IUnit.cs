using DigitalBrain.Contracts;

namespace DigitalBrain;

[NeuronAlias("unit")]
public interface IUnit
{
    Task<Answer> Handle(Ask ask, CancellationToken ct = default);
}
