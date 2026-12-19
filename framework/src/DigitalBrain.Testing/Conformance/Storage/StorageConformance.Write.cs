using System.Text;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Operations;
using Xunit;

namespace DigitalBrain.Testing.Conformance.Storage;

public abstract partial class StorageConformance<TStorage>
{
    [Fact(Timeout = Timeout)]
    public async Task RenameOverwriteReplacesExactlyOneDestination()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        await Require(s, ItemFlags.Write | ItemFlags.Rename, ct).ConfigureAwait(false);
        var folder = await SeedFolder(s.Storage, ct).ConfigureAwait(false);
        var sourceName = Unique("staged") + ".txt";
        var targetName = Unique("target") + ".txt";
        await Succeeds(s, WritePlan.WriteFile(folder, sourceName, Encoding.UTF8.GetBytes("verified replacement")), ct).ConfigureAwait(false);
        await Succeeds(s, WritePlan.WriteFile(folder, targetName, Encoding.UTF8.GetBytes("original")), ct).ConfigureAwait(false);
        var source = await Child(s.Storage, folder, sourceName, ct).ConfigureAwait(false);
        await Succeeds(s, WritePlan.Rename(source.Id, targetName, ConflictPolicy.Overwrite), ct).ConfigureAwait(false);
        var items = await All(s.Storage, folder, new ListQuery(), ct).ConfigureAwait(false);
        Assert.DoesNotContain(items, item => item.Name == sourceName);
        var target = Assert.Single(items, item => item.Name == targetName);
        Assert.Equal("verified replacement", await s.Storage.ReadText(target.Id, ct).ConfigureAwait(false));
    }

    [Fact(Timeout = Timeout)]
    public async Task CreateFolderThenStat()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        await Require(s, ItemFlags.CreateFolder, ct).ConfigureAwait(false);
        var folder = await SeedFolder(s.Storage, ct).ConfigureAwait(false);
        var name = Unique("folder");
        await Succeeds(s, WritePlan.CreateFolder(folder, name), ct).ConfigureAwait(false);
        var created = await Child(s.Storage, folder, name, ct).ConfigureAwait(false);
        Assert.Equal(ItemKind.Folder, (await s.Storage.Stat(created.Id, ct).ConfigureAwait(false)).Kind);
    }

    [Fact(Timeout = Timeout)]
    public async Task WriteFileThenRead()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        await Require(s, ItemFlags.Write, ct).ConfigureAwait(false);
        var folder = await SeedFolder(s.Storage, ct).ConfigureAwait(false);
        var name = Unique("write") + ".txt";
        var bytes = Encoding.UTF8.GetBytes("written by the kit");
        await Succeeds(s, WritePlan.WriteFile(folder, name, bytes), ct).ConfigureAwait(false);
        var written = await Child(s.Storage, folder, name, ct).ConfigureAwait(false);
        Assert.True((await s.Storage.Read(written.Id, null, ct).ConfigureAwait(false)).Bytes.Span.SequenceEqual(bytes), $"{name} reads back different bytes");
    }

    [Fact(Timeout = Timeout)]
    public async Task RenameKeepsContent()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        await Require(s, ItemFlags.Rename, ct).ConfigureAwait(false);
        var folder = await SeedFolder(s.Storage, ct).ConfigureAwait(false);
        var plan = await Plan(s, ct).ConfigureAwait(false);
        var name = Unique("renamed") + ".txt";
        await Succeeds(s, WritePlan.Rename(plan.Id, name), ct).ConfigureAwait(false);
        var names = (await All(s.Storage, folder, new ListQuery(), ct).ConfigureAwait(false)).Select(item => item.Name).ToList();
        Assert.Contains(name, names);
        Assert.DoesNotContain(StorageSeed.PlanName, names);
        var renamed = await Child(s.Storage, folder, name, ct).ConfigureAwait(false);
        Assert.True((await s.Storage.Read(renamed.Id, null, ct).ConfigureAwait(false)).Bytes.Span.SequenceEqual(StorageSeed.PlanBytes.Span), "renamed file content changed");
    }

    [Fact(Timeout = Timeout)]
    public async Task CopyLeavesSource()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        await Require(s, ItemFlags.Copy, ct).ConfigureAwait(false);
        var folder = await SeedFolder(s.Storage, ct).ConfigureAwait(false);
        var plan = await Plan(s, ct).ConfigureAwait(false);
        var notes = await Child(s.Storage, folder, StorageSeed.NotesFolder, ct).ConfigureAwait(false);
        await Succeeds(s, WritePlan.Copy(plan.Id, notes.Id), ct).ConfigureAwait(false);
        var copy = await Child(s.Storage, notes.Id, StorageSeed.PlanName, ct).ConfigureAwait(false);
        Assert.NotEqual(plan.Id, copy.Id);
        Assert.True((await s.Storage.Read(copy.Id, null, ct).ConfigureAwait(false)).Bytes.Span.SequenceEqual(StorageSeed.PlanBytes.Span), "the copy differs");
        Assert.Equal(StorageSeed.PlanName, (await s.Storage.Stat(plan.Id, ct).ConfigureAwait(false)).Name);
    }

    [Fact(Timeout = Timeout)]
    public async Task MoveRemovesSource()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        await Require(s, ItemFlags.Move, ct).ConfigureAwait(false);
        var folder = await SeedFolder(s.Storage, ct).ConfigureAwait(false);
        var plan = await Plan(s, ct).ConfigureAwait(false);
        var notes = await Child(s.Storage, folder, StorageSeed.NotesFolder, ct).ConfigureAwait(false);
        await Succeeds(s, WritePlan.Move(plan.Id, notes.Id), ct).ConfigureAwait(false);
        Assert.DoesNotContain(await All(s.Storage, folder, new ListQuery(), ct).ConfigureAwait(false), item => item.Name == StorageSeed.PlanName);
        var moved = await Child(s.Storage, notes.Id, StorageSeed.PlanName, ct).ConfigureAwait(false);
        Assert.True((await s.Storage.Read(moved.Id, null, ct).ConfigureAwait(false)).Bytes.Span.SequenceEqual(StorageSeed.PlanBytes.Span), "the moved file differs");
    }

    [Fact(Timeout = Timeout)]
    public async Task DeleteMovesToTrash()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        await Require(s, ItemFlags.Trash, ct).ConfigureAwait(false);
        var folder = await SeedFolder(s.Storage, ct).ConfigureAwait(false);
        var plan = await Plan(s, ct).ConfigureAwait(false);
        var delete = WritePlan.Delete(plan.Id);
        Assert.False(delete.Permanent, "delete must default to the trash");
        await Succeeds(s, delete, ct).ConfigureAwait(false);
        Assert.DoesNotContain(await All(s.Storage, folder, new ListQuery(), ct).ConfigureAwait(false), item => item.Id == plan.Id || item.Name == StorageSeed.PlanName);
    }

    [Fact(Timeout = Timeout)]
    public async Task DeletePermanentRemoves()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        await Require(s, ItemFlags.Delete, ct).ConfigureAwait(false);
        var folder = await SeedFolder(s.Storage, ct).ConfigureAwait(false);
        var plan = await Plan(s, ct).ConfigureAwait(false);
        await Succeeds(s, WritePlan.Delete(plan.Id, permanent: true), ct).ConfigureAwait(false);
        Assert.DoesNotContain(await All(s.Storage, folder, new ListQuery(), ct).ConfigureAwait(false), item => item.Name == StorageSeed.PlanName);
        var error = await Assert.ThrowsAnyAsync<StorageException>(() => s.Storage.Stat(plan.Id, ct)).ConfigureAwait(false);
        Assert.Equal("not-found", error.Code);
    }

    [Fact(Timeout = Timeout)]
    public async Task WriteConflictFailsByDefault()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        await Require(s, ItemFlags.Write, ct).ConfigureAwait(false);
        var folder = await SeedFolder(s.Storage, ct).ConfigureAwait(false);
        var plan = WritePlan.WriteFile(folder, StorageSeed.PlanName, "overwritten"u8.ToArray());
        Assert.Equal(ConflictPolicy.Fail, plan.Conflict);
        var result = await Run(s, plan, ct).ConfigureAwait(false);
        var failed = Assert.IsType<OperationResult.Failed>(result);
        Assert.Equal("conflict", failed.Code);
        var original = await Plan(s, ct).ConfigureAwait(false);
        Assert.True((await s.Storage.Read(original.Id, null, ct).ConfigureAwait(false)).Bytes.Span.SequenceEqual(StorageSeed.PlanBytes.Span), "Plan.txt was overwritten");
    }

    [Fact(Timeout = Timeout)]
    public async Task DryRunChangesNothing()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        await Require(s, ItemFlags.CreateFolder, ct).ConfigureAwait(false);
        var folder = await SeedFolder(s.Storage, ct).ConfigureAwait(false);
        var before = (await All(s.Storage, folder, new ListQuery(), ct).ConfigureAwait(false)).Select(item => item.Name).ToList();
        var name = Unique("dry");
        var result = await Run(s, WritePlan.CreateFolder(folder, name) with { DryRun = true }, ct).ConfigureAwait(false);
        var planned = Assert.IsType<OperationResult.Planned>(result);
        Assert.NotEmpty(planned.Steps);
        var after = (await All(s.Storage, folder, new ListQuery(), ct).ConfigureAwait(false)).Select(item => item.Name).ToList();
        Assert.Equal(before, after);
    }

    [Fact(Timeout = Timeout)]
    public async Task CrossConnectionMoveCopiesVerifiesThenDeletes()
    {
        var (source, ct) = await Open().ConfigureAwait(false);
        var target = await Connect(StorageSeed.Canonical, ct).ConfigureAwait(false);
        await Require(target, ItemFlags.Write, ct).ConfigureAwait(false);
        var sourceFlags = (await source.Storage.Describe(ct).ConfigureAwait(false)).Flags;
        Assert.SkipUnless(sourceFlags.HasFlag(ItemFlags.Trash) || sourceFlags.HasFlag(ItemFlags.Delete), $"{typeof(TStorage).Name} offers neither Trash nor Delete");

        var plan = await Plan(source, ct).ConfigureAwait(false);
        var targetFolder = await SeedFolder(target.Storage, ct).ConfigureAwait(false);
        var name = Unique("moved") + ".txt";
        ItemId copied;
        await using (var read = await source.Storage.OpenRead(plan.Id, null, ct).ConfigureAwait(false))
        {
            await using var write = await target.Storage.OpenWrite(WritePlan.WriteFile(targetFolder, name), ct).ConfigureAwait(false);
            await read.Content.CopyToAsync(write.Content, ct).ConfigureAwait(false);
            copied = await write.Commit(ct).ConfigureAwait(false);
        }
        Assert.True((await target.Storage.Read(copied, null, ct).ConfigureAwait(false)).Bytes.Span.SequenceEqual(StorageSeed.PlanBytes.Span), "the copy does not verify");

        await Succeeds(source, WritePlan.Delete(plan.Id, permanent: !sourceFlags.HasFlag(ItemFlags.Trash)), ct).ConfigureAwait(false);
        Assert.DoesNotContain(await All(source.Storage, await SeedFolder(source.Storage, ct).ConfigureAwait(false), new ListQuery(), ct).ConfigureAwait(false), item => item.Name == StorageSeed.PlanName);
        Assert.Equal(name, (await target.Storage.Stat(copied, ct).ConfigureAwait(false)).Name);
    }
}
