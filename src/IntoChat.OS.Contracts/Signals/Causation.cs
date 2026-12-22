namespace IntoChat.OS;

public static class Causation
{
    public static string Address(NeuronId publisher, long sequence) => $"{publisher}:{sequence}";
}
