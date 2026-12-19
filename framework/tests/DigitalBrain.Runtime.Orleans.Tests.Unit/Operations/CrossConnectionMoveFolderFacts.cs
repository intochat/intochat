using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Operations;
using DigitalBrain.Testing.Conformance.Storage;

namespace DigitalBrain.Runtime.Orleans.Tests.Unit.Operations;

public sealed class CrossConnectionMoveFolderFacts
{
    private readonly CrossConnectionMoveFacts _fixture = new();

    [Fact]
    public async Task A_folder_move_copies_recursively_and_deletes_the_source_only_after_every_child_verified()
    {
        var folder = _fixture.MemoryA.AddFolder(_fixture.MemoryA.Root, "Project");
        _fixture.MemoryA.AddFile(folder, "one.txt", Trees.Bytes("1"));
        var inner = _fixture.MemoryA.AddFolder(folder, "Inner");
        _fixture.MemoryA.AddFile(inner, "two.txt", Trees.Bytes("22"));
        using var operation = new RecordingOperation();

        var result = await _fixture.Runner().Run(WritePlan.Move(folder, _fixture.MemoryB.Root), operation);

        Assert.IsType<OperationResult.Succeeded>(result);
        var copied = (await _fixture.MemoryB.Named(_fixture.MemoryB.Root, "Project"))!;
        Assert.Equal("1", await _fixture.MemoryB.Text((await _fixture.MemoryB.Named(copied.Id, "one.txt"))!.Id));
        var copiedInner = (await _fixture.MemoryB.Named(copied.Id, "Inner"))!;
        Assert.Equal("22", await _fixture.MemoryB.Text((await _fixture.MemoryB.Named(copiedInner.Id, "two.txt"))!.Id));
        Assert.Empty(await _fixture.MemoryA.Children(_fixture.MemoryA.Root));

        var log = _fixture.Log.ToList();
        var delete = log.IndexOf("a:Write:Delete");
        Assert.True(delete > log.FindLastIndex(entry => entry == "b:Stat"), string.Join(", ", log));
        Assert.Equal(2, log.Count(entry => entry == "b:OpenWrite"));
    }

    [Fact]
    public async Task A_failed_source_delete_after_a_verified_copy_reports_the_partial_state_and_keeps_both_copies()
    {
        var file = _fixture.MemoryA.AddFile(_fixture.MemoryA.Root, "doc.txt", Trees.Bytes("hello"));
        _fixture.FaultyA.FailDeletes = true;
        using var operation = new RecordingOperation();

        var result = await _fixture.Runner().Run(WritePlan.Move(file, _fixture.MemoryB.Root), operation);

        Assert.Equal("source-delete-failed", Assert.IsType<OperationResult.Failed>(result).Code);
        Assert.Equal("hello", await _fixture.MemoryA.Text(file));
        Assert.Equal("hello", await _fixture.MemoryB.Text((await _fixture.MemoryB.Named(_fixture.MemoryB.Root, "doc.txt"))!.Id));
    }

    [Fact]
    public async Task A_cross_connection_dry_run_lists_copy_verify_and_delete_steps_and_changes_nothing()
    {
        var file = _fixture.MemoryA.AddFile(_fixture.MemoryA.Root, "doc.txt", Trees.Bytes("hello"));
        using var operation = new RecordingOperation();

        var result = await _fixture.Runner().Run(WritePlan.Move(file, _fixture.MemoryB.Root) with { DryRun = true }, operation);

        var planned = Assert.IsType<OperationResult.Planned>(result);
        Assert.Equal([$"copy a:{file.Value} -> b:doc.txt", "verify b:doc.txt", $"delete a:{file.Value} to-trash"], planned.Steps);
        Assert.Empty(await _fixture.MemoryB.Children(_fixture.MemoryB.Root));
        Assert.Equal("hello", await _fixture.MemoryA.Text(file));
    }
}
