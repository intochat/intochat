namespace DigitalBrain;

public enum AuthorityRing : byte
{
    Kernel = 0,
    Owner = 1,
    Imported = 2,
}

public static class AuthorityRingRules
{
    public static bool CanOverwrite(this AuthorityRing candidateRing, AuthorityRing existingRing)
        => candidateRing <= existingRing;

    public static bool CanVetoStimulusFrom(this AuthorityRing guardRing, AuthorityRing stimulusRing)
        => guardRing <= AuthorityRing.Owner || guardRing <= stimulusRing;

    public static bool CanInhibitNeuronIn(this AuthorityRing synapseRing, BrainId targetNeuronBrain)
        => !(synapseRing == AuthorityRing.Imported && targetNeuronBrain.IsSystem);
}
