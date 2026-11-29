namespace DigitalBrain.Runtime.Orleans.Tests.Integration.Storage;

// A brain store written by the code before OS-28 moved the brain-log seal onto DigitalBrain.Cryptography.Aead: the journal key
// (brain.key, wrapped by the configured custody), a snapshot after the first write and a segment holding the second. The layout
// is frozen, so it must still open and replay byte-for-byte.
public sealed class GoldenStoreFacts
{
    private static readonly Dictionary<string, string> Files = new(StringComparer.Ordinal)
    {
        ["state/7dc96f776c8423e57a2785489a3f9c43fb6e756876d6ad9a9cac4aa4e72ec193/a6345f9bd75646afbfdffc7a63ed55dc.log"] = "REJMRwLTAAAA9XyCDedcf774fBaLr62GTH75WsKWYJ0YX2eQrBeI74Z7gJVEhddGsGl4K/Wu3vKnEdYaaPugWGqZfcFvxoKIcuSAMTPNGeyAQjUrJJ4yzfiwXsCe7hnwsgO3ae5Ho4yhyb8V8TSSS8oEUN1II0J09MPCWYqoBf3zlZq/09tAzb/YzvuajcX9rPbJNTHaLBfBrIvC+pkgWr8HtQNS/UpwhY13KREUZyR9nf+G3r4Jz8wnxnOJdqM0JIhVXTjof9IXuD3SwQmxgNFp93/+Gc9zDP6PsA==",
        ["state/7dc96f776c8423e57a2785489a3f9c43fb6e756876d6ad9a9cac4aa4e72ec193/a6345f9bd75646afbfdffc7a63ed55dc.snapshot"] = "iS6oPBjHsYPGf5R4eCfQdpJDSNctz8tTGnkzoq0tdqbgxFesWch3IbdqnyfGcrxxPWX+qgYp4VIshU0ExKcsi1KNd71+VwgCpzwiwXS7SFFQwJtJFfs3jTk53BTgo6VbvrJQBK6U0VWpnctB8lUFeKQs4xpIFzDDoO8EfIyFpFqfBvmb86QAhhxJEhxLbO/Mv0KIo71mNmag4XiUb0m2fZLoSkEvs40HZSBmlCutPP0G9qmW8YfLbNqeDLvNZihRxtUuKhHzVKh6EW//V40KsxtI2kn/urTS7xR+F1zrLab5BelsttPH5k0HWqLEynH9QgSwTts08XqkZmR5YuYEp+NjTc0yDLcK9cYu87ciny6Wc6/UtE9WwMR6iCzulAo4QQ2j",
        ["state/7dc96f776c8423e57a2785489a3f9c43fb6e756876d6ad9a9cac4aa4e72ec193/brain.key"] = "47o4RjDfIl1UhUlhG7bOXN21klcNcB4r+9SMnFFAXQ37JNKMW4+s3MzMppDErSm7ceDLtUQ5YtD9iYkQ",
        ["state/7dc96f776c8423e57a2785489a3f9c43fb6e756876d6ad9a9cac4aa4e72ec193/current"] = "YTYzNDVmOWJkNzU2NDZhZmJmZGZmYzdhNjNlZDU1ZGM=",
    };

    [Fact]
    public async Task A_store_written_before_still_opens_and_replays()
    {
        using var home = new TempHome();
        foreach (var (path, base64) in Files)
        {
            var file = Path.Combine(home.Path, path);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, Convert.FromBase64String(base64));
        }

        await using var store = new BrainStore(home.Path);
        var read = new TestGrainState<Memo>();
        await store.Storage.ReadStateAsync("state", BrainStore.GrainOf(BrainStore.P), read);
        Assert.True(read.RecordExists);
        Assert.Equal("second", read.State.Title);
        Assert.Equal(["a", "b"], read.State.Tags);
        Assert.Equal("2", read.ETag);
        var page = await store.History().Read(BrainStore.P, 0, 10, TestContext.Current.CancellationToken);
        Assert.Equal([new Note("one"), new Note("two")], page.Signals.Select(s => s.Signal));

        // The current code appends to the store and replays the old and new segments together.
        read.State = new Memo("third", 3, ["c"]);
        await store.Storage.WriteStateAsync("state", BrainStore.GrainOf(BrainStore.P), read, BrainStore.P.ToString(), [new Note("three")]);
        await store.Reopen();
        var reread = new TestGrainState<Memo>();
        await store.Storage.ReadStateAsync("state", BrainStore.GrainOf(BrainStore.P), reread);
        Assert.Equal("third", reread.State.Title);
        page = await store.History().Read(BrainStore.P, 0, 10, TestContext.Current.CancellationToken);
        Assert.Equal([new Note("one"), new Note("two"), new Note("three")], page.Signals.Select(s => s.Signal));
        Assert.Equal(Convert.FromBase64String(Files[Path.GetRelativePath(home.Path, store.DirectoryOf()).Replace(Path.DirectorySeparatorChar, '/') + "/brain.key"]), File.ReadAllBytes(Path.Combine(store.DirectoryOf(), "brain.key")));
    }
}
