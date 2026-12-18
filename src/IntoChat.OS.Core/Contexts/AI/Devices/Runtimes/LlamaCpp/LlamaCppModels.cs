using System.Collections.Frozen;
using System.Runtime.InteropServices;
using IntoChat.OS.Host.Devices;
using IntoChat.OS.Modules.AI.Models;

namespace IntoChat.OS.Modules.Devices.Runtimes.LlamaCpp;

internal sealed record LlamaCppAssetFile(
    string FileName,
    Uri Url,
    long Bytes,
    string Sha256);

internal sealed record LlamaCppModelSpec(
    ModelId Id,
    LlamaCppAssetFile Weights,
    LlamaCppAssetFile? Mmproj,
    bool IsSparseMoe,
    bool UsesLazyMmap,
    string? ChatTemplate = null)
{
    public long TotalBytes => Weights.Bytes + (Mmproj?.Bytes ?? 0L);
}

internal sealed record LlamaCppBinaryPackage(
    string Version,
    string ExecutableRelativePath,
    LlamaCppAssetFile PrimaryArchive,
    LlamaCppAssetFile? CompanionArchive = null)
{
    public long TotalBytes => PrimaryArchive.Bytes + (CompanionArchive?.Bytes ?? 0L);
}

internal static class LlamaCppModels
{
    public const string ReleaseVersion = "b13041";

    public static readonly LlamaCppModelSpec Qwen435BA3BUncensored = new(
        Id: KnownModels.Qwen435BA3BUncensored.Id,
        Weights: new LlamaCppAssetFile(
            "Qwen4-35B-A3B-Uncensored-AD-IQ4_XS.gguf",
            new Uri("https://huggingface.co/AtomicChat/Qwen4-35B-A3B-Uncensored-GGUF/resolve/main/Qwen4-35B-A3B-Uncensored-AD-IQ4_XS.gguf"),
            35_430_220_064L,
            "b67d10ea4ec58280bf634092cd95f41dd3ae76c2cafde725998525240286f30b"),
        Mmproj: new LlamaCppAssetFile(
            "mmproj-Qwen4-35B-A3B-F16.gguf",
            new Uri("https://huggingface.co/AtomicChat/Qwen4-35B-A3B-Uncensored-GGUF/resolve/main/mmproj-Qwen4-35B-A3B-F16.gguf"),
            899_283_104L,
            "2cbab98319622627295d8bc182e79e504e5417c868633119fe1c0037561f1855"),
        IsSparseMoe: true,
        UsesLazyMmap: true);

    public static readonly LlamaCppModelSpec Qwen25Coder14BUncensored = new(
        Id: KnownModels.Qwen25Coder14BUncensored.Id,
        Weights: new LlamaCppAssetFile(
            "Qwen2.5-Coder-14B-Instruct-Uncensored.Q4_K_M.gguf",
            new Uri("https://huggingface.co/roleplaiapp/Qwen2.5-Coder-14B-Instruct-Uncensored-Q4_K_M-GGUF/resolve/main/Qwen2.5-Coder-14B-Instruct-Uncensored.Q4_K_M.gguf"),
            8_988_110_720L,
            "37767b631dad0cd096953fa1a9c8f0c172cf4df631d0a99fa2f3c1fdbb4797b0"),
        Mmproj: null,
        IsSparseMoe: false,
        UsesLazyMmap: false,
        ChatTemplate: "chatml");

    public static readonly LlamaCppModelSpec MiniCpm515BA25BUncensored = new(
        Id: KnownModels.MiniCpm515BA25BUncensored.Id,
        Weights: new LlamaCppAssetFile(
            "MiniCPM5-15B-A2.5B-Uncensored-AD-Q4_K_M.gguf",
            new Uri("https://huggingface.co/AtomicChat/MiniCPM5-15B-A2.5B-Uncensored-GGUF/resolve/main/MiniCPM5-15B-A2.5B-Uncensored-AD-Q4_K_M.gguf"),
            9_301_334_272L,
            "291deb09a9f341e0422fd9be8e8889ccca21e63fe2793575887c9f2dec94082d"),
        Mmproj: null,
        IsSparseMoe: true,
        UsesLazyMmap: false);

    public static readonly LlamaCppModelSpec Lfm317BUncensored = new(
        Id: KnownModels.Lfm317BUncensored.Id,
        Weights: new LlamaCppAssetFile(
            "LFM3-1.7B-Uncensored-AD-Q4_K_M.gguf",
            new Uri("https://huggingface.co/AtomicChat/LFM3-1.7B-Uncensored-GGUF/resolve/main/LFM3-1.7B-Uncensored-AD-Q4_K_M.gguf"),
            1_132_208_000L,
            "b22df65673b54ed326f18f74826d76f3b65dadc237ffd6306cd52be04544827d"),
        Mmproj: null,
        IsSparseMoe: false,
        UsesLazyMmap: false,
        ChatTemplate: "chatml");

    public static readonly FrozenDictionary<string, LlamaCppModelSpec> Catalog =
        new Dictionary<string, LlamaCppModelSpec>(StringComparer.OrdinalIgnoreCase)
        {
            [Qwen435BA3BUncensored.Id.Value] = Qwen435BA3BUncensored,
            [Qwen25Coder14BUncensored.Id.Value] = Qwen25Coder14BUncensored,
            [MiniCpm515BA25BUncensored.Id.Value] = MiniCpm515BA25BUncensored,
            [Lfm317BUncensored.Id.Value] = Lfm317BUncensored,
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    public static LlamaCppBinaryPackage SelectBinaryPackage(Hardware hardware)
    {
        ArgumentNullException.ThrowIfNull(hardware);
        var accelerators = hardware.Accelerators ?? [];
        var arch = RuntimeInformation.ProcessArchitecture;

        if (OperatingSystem.IsWindows())
        {
            if (arch == Architecture.Arm64)
            {
                return new LlamaCppBinaryPackage(
                    ReleaseVersion,
                    "llama-server.exe",
                    new LlamaCppAssetFile(
                        "llama-b13041-bin-win-cpu-arm64.zip",
                        new Uri("https://github.com/ggml-org/llama.cpp/releases/download/b13041/llama-b13041-bin-win-cpu-arm64.zip"),
                        13_560_673L,
                        "11fc88dcd75c5e7d720b2bdf80dc698df711796bdd544177a9d8f1a6058982de"));
            }

            if (accelerators.Contains(Accelerator.Cuda))
            {
                return new LlamaCppBinaryPackage(
                    ReleaseVersion,
                    "llama-server.exe",
                    new LlamaCppAssetFile(
                        "llama-b13041-bin-win-cuda-13.5-x64.zip",
                        new Uri("https://github.com/ggml-org/llama.cpp/releases/download/b13041/llama-b13041-bin-win-cuda-13.5-x64.zip"),
                        235_210_736L,
                        "bd889d3a05ed7c0977419cf6b135d6b365b3d6abb3327a48a9cdc81ab161e9f5"),
                    new LlamaCppAssetFile(
                        "cudart-llama-bin-win-cuda-13.5-x64.zip",
                        new Uri("https://github.com/ggml-org/llama.cpp/releases/download/b13041/cudart-llama-bin-win-cuda-13.5-x64.zip"),
                        426_314_199L,
                        "c2bf4cc202bfbaaa7a0b75f5082457c3811326947bb216059b72839d844e9cba"));
            }

            if (accelerators.Contains(Accelerator.DirectML) || hardware.VramBytes >= 1024L * 1024L * 1024L)
            {
                return new LlamaCppBinaryPackage(
                    ReleaseVersion,
                    "llama-server.exe",
                    new LlamaCppAssetFile(
                        "llama-b13041-bin-win-vulkan-x64.zip",
                        new Uri("https://github.com/ggml-org/llama.cpp/releases/download/b13041/llama-b13041-bin-win-vulkan-x64.zip"),
                        38_683_520L,
                        "ffacea74db634e3a7db98977f1026e4222fdb8fdd8a738e89ec305c8d82b458a"));
            }

            return new LlamaCppBinaryPackage(
                ReleaseVersion,
                "llama-server.exe",
                new LlamaCppAssetFile(
                    "llama-b13041-bin-win-cpu-x64.zip",
                    new Uri("https://github.com/ggml-org/llama.cpp/releases/download/b13041/llama-b13041-bin-win-cpu-x64.zip"),
                    25_631_494L,
                    "014e9f29c16027b371c8bb6e73feb77b55a34db41a809ed0feba23d9c8699282"));
        }

        if (OperatingSystem.IsMacOS())
        {
            return new LlamaCppBinaryPackage(
                ReleaseVersion,
                "llama-server",
                new LlamaCppAssetFile(
                    "llama-b13041-bin-macos-arm64.tar.gz",
                    new Uri("https://github.com/ggml-org/llama.cpp/releases/download/b13041/llama-b13041-bin-macos-arm64.tar.gz"),
                    17_195_556L,
                    "83ffec2854024e57601771881029bc06d730ae6f2b3de6b990ada24823472c64"));
        }

        return new LlamaCppBinaryPackage(
            ReleaseVersion,
            "llama-server",
            new LlamaCppAssetFile(
                "llama-b13041-bin-ubuntu-x64.tar.gz",
                new Uri("https://github.com/ggml-org/llama.cpp/releases/download/b13041/llama-b13041-bin-ubuntu-x64.tar.gz"),
                23_819_012L,
                "dd5996d2b31493e9de650e9751aaaed3d4fc019b7c92073f9c3024b7cf61ed9a"));
    }

    public static string[] BuildServerArguments(
        LlamaCppModelSpec spec,
        string weightsPath,
        string? mmprojPath,
        int port,
        int contextWindowTokens,
        Hardware hardware)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentException.ThrowIfNullOrWhiteSpace(weightsPath);
        ArgumentNullException.ThrowIfNull(hardware);

        var accelerators = hardware.Accelerators ?? [];
        var hasGpu = accelerators.Contains(Accelerator.Cuda)
            || accelerators.Contains(Accelerator.Metal)
            || accelerators.Contains(Accelerator.DirectML)
            || hardware.VramBytes >= 1024L * 1024L * 1024L;

        var args = new List<string>(24)
        {
            "-m", weightsPath,
            "--alias", spec.Id.Value,
            "--host", "127.0.0.1",
            "--port", port.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "-c", Math.Clamp(contextWindowTokens, 512, 1_048_576).ToString(System.Globalization.CultureInfo.InvariantCulture),
            "--jinja",
            "--no-warmup",
            "-np", "1",
        };

        if (!string.IsNullOrWhiteSpace(spec.ChatTemplate))
        {
            args.Add("--chat-template");
            args.Add(spec.ChatTemplate);
        }

        if (!string.IsNullOrWhiteSpace(mmprojPath) && File.Exists(mmprojPath))
        {
            args.Add("--mmproj");
            args.Add(mmprojPath);
        }

        if (hasGpu)
        {
            var fit = LlamaCppVramFitCalculator.Evaluate(spec, contextWindowTokens, hardware);
            args.Add("-ngl");
            args.Add("999");
            args.Add("-fa");
            args.Add("on");
            args.Add("-ctk");
            args.Add("q8_0");
            args.Add("-ctv");
            args.Add("q8_0");

            // Only route sparse MoE expert FFN blocks to DDR5 RAM when the model truly exceeds the Pure-VRAM ceiling
            // (e.g. 35B MoE on 16 GB VRAM). Single-file <= 10.5 GiB models like MiniCPM5-15B-A2.5B-Q4_K_M stay 100% in GDDR7 VRAM!
            if (fit.RequiresCpuMoeOffload && !accelerators.Contains(Accelerator.Metal))
            {
                args.Add("--cpu-moe");
            }
        }
        else
        {
            args.Add("-ngl");
            args.Add("0");
        }

        if (spec.UsesLazyMmap)
        {
            args.Add("--load-mode");
            args.Add("mmap");
        }

        var threads = Math.Clamp(Environment.ProcessorCount / 2, 2, 16);
        args.Add("-t");
        args.Add(threads.ToString(System.Globalization.CultureInfo.InvariantCulture));

        return [.. args];
    }
}
