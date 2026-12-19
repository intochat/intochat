namespace DigitalBrain;

public static class Causation
{
    public static string Address(NeuronId publisher, long sequence) => $"{publisher}:{sequence}";
}
