using System.Diagnostics.CodeAnalysis;

namespace IntoChat;

public static class BrainIdExtensions
{
    extension(BrainId brain)
    {
        public static BrainId Kernel => new("@kernel");

        public static BrainId System(string name)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            return new BrainId(name[0] == '@' ? name : "@" + name);
        }

        public bool IsSystem => brain.Value is ['@', ..];

        public static bool TryParse([NotNullWhen(true)] string? text, out BrainId id)
            => BrainId.TryParse(text, null, out id);
    }

    extension(CauseId)
    {
        public static CauseId New()
            => new(BitConverter.ToUInt128(Guid.NewGuid().ToByteArray()));
    }
}
