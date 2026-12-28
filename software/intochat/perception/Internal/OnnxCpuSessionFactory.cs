using Microsoft.ML.OnnxRuntime;

namespace IntoChat.Software.Perception.Internal;

/// <summary>
/// Creates ONNX Runtime <see cref="SessionOptions"/> strictly pinned to CPU execution
/// (0 MB GPU VRAM allocated so the active LLM owns 100% of GPU VRAM).
/// </summary>
internal static class OnnxCpuSessionFactory
{
    public const string CpuExecutionProvider = "CPUExecutionProvider";
    public const long AllocatedGpuVramBytes = 0L;

    public static SessionOptions CreateCpuOnly(int intraOpNumThreads = 2)
    {
        var opts = new SessionOptions
        {
            ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            IntraOpNumThreads = Math.Clamp(intraOpNumThreads, 1, 8),
            EnableMemoryPattern = true,
            EnableCpuMemArena = true,
        };
        opts.AppendExecutionProvider_CPU(0);
        return opts;
    }

    public static string ResolveModelDirectory(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured.Trim();
        }

        var home = Environment.GetEnvironmentVariable("INTOCHAT_HOME");
        if (!string.IsNullOrWhiteSpace(home))
        {
            return Path.Combine(home, "models", "perception");
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".intochat",
            "models",
            "perception");
    }
}
