using System.Text.Json.Serialization;
using IntoChat.Sdk.Storage.Operations;

namespace IntoChat.Sdk.Storage;

public enum WriteKind
{
    CreateFolder,

    WriteFile,

    Move,

    Copy,

    Rename,

    Delete,
}

public enum ConflictPolicy
{
    Fail,

    Rename,

    Overwrite,
}

[GenerateSerializer]
public sealed record WritePlan(
    [property: Id(0)] WriteKind Kind,
    [property: Id(1)] ItemId? Source,
    [property: Id(2)] ItemId? TargetFolder,
    [property: Id(3)] string? Name,
    [property: Id(4)] ConflictPolicy Conflict = ConflictPolicy.Fail,
    [property: Id(5)] bool Permanent = false,
    [property: Id(6)] ReadOnlyMemory<byte>? Inline = null,
    bool DryRun = false) : OperationPlan(DryRun)
{
    [Id(8)]
    public bool RequiresPerson { get; init; }

    [JsonIgnore]
    public override ReadOnlyMemory<byte>? Payload => Inline;

    public override OperationPlan Persisted() => this with { Inline = null };

    public override OperationPlan WithPayload(ReadOnlyMemory<byte> payload) => this with { Inline = payload };

    public static WritePlan CreateFolder(ItemId parent, string name, ConflictPolicy conflict = ConflictPolicy.Fail) =>
        new(WriteKind.CreateFolder, null, parent, Named(name), conflict);

    public static WritePlan WriteFile(ItemId folder, string name, ReadOnlyMemory<byte>? content = null, ConflictPolicy conflict = ConflictPolicy.Fail) =>
        new(WriteKind.WriteFile, null, folder, Named(name), conflict, Inline: content);

    public static WritePlan Move(ItemId source, ItemId folder, ConflictPolicy conflict = ConflictPolicy.Fail) =>
        new(WriteKind.Move, source, folder, null, conflict);

    public static WritePlan Copy(ItemId source, ItemId folder, ConflictPolicy conflict = ConflictPolicy.Fail) =>
        new(WriteKind.Copy, source, folder, null, conflict);

    public static WritePlan Rename(ItemId source, string name, ConflictPolicy conflict = ConflictPolicy.Fail) =>
        new(WriteKind.Rename, source, null, Named(name), conflict);

    public static WritePlan Delete(ItemId source, bool permanent = false) =>
        new(WriteKind.Delete, source, null, null, ConflictPolicy.Fail, permanent);

    private static string Named(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return name;
    }
}
