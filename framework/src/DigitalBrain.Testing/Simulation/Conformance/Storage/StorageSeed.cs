using System.Globalization;
using System.Text;
using DigitalBrain.Capabilities.Storage;

namespace DigitalBrain.Testing.Conformance.Storage;

public sealed record SeedEntry(string Path, ItemKind Kind, ReadOnlyMemory<byte> Bytes);

public sealed class StorageSeed
{
    public const string NotesFolder = "Notes";
    public const string NoteName = "a.txt";
    public const string NoteText = "hello kit";
    public const string PlanName = "Plan.txt";
    public const string ManyFolder = "Many";
    public const int ManyCount = 250;
    public const string LeafName = "leaf.txt";

    public static IReadOnlyList<string> DeepChain { get; } = ["Deep", "1", "2", "3"];

    public static StorageSeed Canonical { get; } = Build();

    public static ReadOnlyMemory<byte> PlanBytes { get; } = Enumerable.Range(0, 16).Select(value => (byte)value).ToArray();

    private StorageSeed(IReadOnlyList<SeedEntry> entries) => Entries = entries;

    public IReadOnlyList<SeedEntry> Entries { get; }

    public static string ManyName(int index) => $"f{index:D3}.txt";

    private static StorageSeed Build()
    {
        var entries = new List<SeedEntry>
        {
            Folder(NotesFolder),
            File($"{NotesFolder}/{NoteName}", Encoding.UTF8.GetBytes(NoteText)),
            File(PlanName, Enumerable.Range(0, 16).Select(value => (byte)value).ToArray()),
        };
        var path = string.Empty;
        foreach (var part in DeepChain)
        {
            path = path.Length == 0 ? part : $"{path}/{part}";
            entries.Add(Folder(path));
        }
        entries.Add(File($"{path}/{LeafName}", "leaf"u8.ToArray()));
        entries.Add(Folder(ManyFolder));
        for (var index = 0; index < ManyCount; index++)
        {
            entries.Add(File($"{ManyFolder}/{ManyName(index)}", Encoding.UTF8.GetBytes(index.ToString(CultureInfo.InvariantCulture))));
        }
        return new StorageSeed(entries);
    }

    private static SeedEntry Folder(string path) => new(path, ItemKind.Folder, ReadOnlyMemory<byte>.Empty);

    private static SeedEntry File(string path, byte[] bytes) => new(path, ItemKind.File, bytes);
}
