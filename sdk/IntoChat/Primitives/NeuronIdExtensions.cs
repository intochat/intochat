using System.Diagnostics.CodeAnalysis;

namespace IntoChat;

public static class NeuronIdExtensions
{
    extension(NeuronId id)
    {
        public static NeuronId Parse(string text)
            => NeuronId.Parse(text, null);

        public static bool TryParse([NotNullWhen(true)] string? text, out NeuronId result)
            => NeuronId.TryParse(text, null, out result);

        public void Deconstruct(out BrainId brain, out string type, out string key)
        {
            brain = id.Brain;
            type = id.Type;
            key = id.Key;
        }

        public string FullKey() => $"{id.Brain.Value}/{id.Key}";
    }
}
