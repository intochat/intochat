namespace DigitalBrain.Engine;

public interface IResonanceSynapse : ISynapse
{
    ResonanceSynapseEffect Evaluate(in ResonanceSynapseContext context);

    IResonanceSynapse Adapt(Outcome outcome, float eligibility, float learningRate) => this;
}
