namespace IntoChat.OS.LocalSetup.Tests.Unit;

public sealed class ToolChecksFacts
{
    [Fact]
    public async Task PreflightReportsMissingOllamaModelGpuAndAllGreen()
    {
        var (exit, output) = await Fixtures.RunAsync("no-ollama");
        Assert.Equal(1, exit);
        Assert.Contains("[FAIL] ollama", output, StringComparison.Ordinal);
        Assert.Contains("https://ollama.com/download", output, StringComparison.Ordinal);
        var noOllama = await Fixtures.CollectAsync("no-ollama");
        Assert.DoesNotContain(noOllama.Results, result => result.Id == "model");
        Assert.False(noOllama.OllamaReachable);

        var (exitModel, outModel) = await Fixtures.RunAsync("no-model");
        Assert.Equal(0, exitModel);
        Assert.Contains("[WARN] model", outModel, StringComparison.Ordinal);
        Assert.True((await Fixtures.CollectAsync("no-model")).ModelMissing);

        var (exitGpu, outGpu) = await Fixtures.RunAsync("no-gpu");
        Assert.Equal(0, exitGpu);
        Assert.Contains("CPU mode, expect slow answers", outGpu, StringComparison.Ordinal);
        Assert.False((await Fixtures.CollectAsync("no-gpu")).GpuDetected);

        var green = await Fixtures.CollectAsync("all-green");
        Assert.True(green.GpuDetected && green.OllamaReachable && !green.ModelMissing && green.FlutterAvailable);
        Assert.All(["ollama", "model", "gpu", "dotnet-sdk", "flutter"], id => Assert.Equal(CheckStatus.Pass, Fixtures.Result(green, id).Status));
        Assert.Equal(0, green.ExitCode());

        var overrideReport = await Fixtures.CollectAsync("all-green", new LocalModelOptions { Model = LocalModelOptions.SmallModel });
        Assert.Equal(CheckStatus.Warn, Fixtures.Result(overrideReport, "model").Status);
    }

    [Fact]
    public async Task MissingToolsGpuNameAndTagsParsingBehaveAsExpected()
    {
        var baseJson = await File.ReadAllTextAsync(Fixtures.PathOf("all-green"), TestContext.Current.CancellationToken);
        foreach (var (id, command) in new[] { ("flutter", "flutter --version"), ("dotnet-sdk", "dotnet --version") })
        {
            var json = System.Text.Json.Nodes.JsonNode.Parse(baseJson)!;
            json["commands"]!.AsObject().Remove(command);
            var report = await Preflight.CollectAsync(FakeProbeEnvironment.FromJson(json.ToJsonString()), new PreflightOptions(new LocalModelOptions(), true, "repo"), TestContext.Current.CancellationToken);
            var result = Fixtures.Result(report, id);
            Assert.NotEqual(CheckStatus.Pass, result.Status);
            Assert.False(string.IsNullOrWhiteSpace(result.Fix));
        }

        foreach (var (stdout, message) in new (string, string?)[]
        {
            ("\r\n  RTX A, 8  \r\nRTX B, 4\r\n", "NVIDIA GPU: RTX A, 8 MiB."),
            ("\n\nRTX C, 2 MiB", "NVIDIA GPU: RTX C, 2 MiB."),
            ("RTX D", "NVIDIA GPU: RTX D."),
            (" \n \n", null),
        })
        {
            var json = System.Text.Json.Nodes.JsonNode.Parse(baseJson)!;
            json["commands"]!["nvidia-smi --query-gpu=name,memory.total --format=csv,noheader,nounits"]!["stdout"] = stdout;
            var report = await Preflight.CollectAsync(FakeProbeEnvironment.FromJson(json.ToJsonString()), new PreflightOptions(new LocalModelOptions(), true, "repo"), TestContext.Current.CancellationToken);
            Assert.Equal(message is not null, report.GpuDetected);
            if (message is not null) { Assert.Equal(message, Fixtures.Result(report, "gpu").Message); }
        }

        Assert.True(Checks.ModelPresentCheck.Contains("""{"models":[{"name":"qwen3.5:4b"}]}""", "qwen3.5:4b"));
        Assert.False(Checks.ModelPresentCheck.Contains("""{"models":[{"name":"qwen3.5:4b"}]}""", "qwen3.5:2b"));
        Assert.True(Checks.ModelPresentCheck.Contains("""{"models":[{"name":"tiny:latest"}]}""", "tiny"));
        Assert.False(Checks.ModelPresentCheck.Contains("not json", "qwen3.5:4b"));
    }
}
