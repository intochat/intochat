namespace IntoChat.OS.Sandbox.Wasm;

public sealed record WasmSynapseExecutionRequest(
    string ModuleId,
    ReadOnlyMemory<byte> WasmBinary,
    string Entrypoint,
    ulong MaxFuel,
    bool RequireOutOfProcessIsolation = true);

public sealed record WasmSynapseExecutionResult(
    bool Succeeded,
    ulong FuelConsumed,
    ulong FuelRemaining,
    string? FailureReason,
    double CanonicalNumericOutput = 0d);

public sealed class WasmFuelExhaustedException(string message) : InvalidOperationException(message);

public sealed class WasmFuelMeter(ulong fuelLimit)
{
    public ulong FuelLimit { get; } = fuelLimit;

    public ulong Consumed { get; private set; }

    public ulong Remaining => FuelLimit - Consumed;

    public bool TryConsume(ulong units)
    {
        if (units > Remaining)
        {
            return false;
        }

        Consumed += units;
        return true;
    }

    public void ConsumeOrThrow(ulong units)
    {
        if (!TryConsume(units))
        {
            throw new WasmFuelExhaustedException($"Fuel exhausted: requested {units}, remaining {Remaining}.");
        }
    }
}

public sealed class WasmSynapseSandboxRunner
{
    public WasmSynapseExecutionResult ExecuteBase64(
        string moduleId,
        string wasmBinaryBase64,
        string entrypoint,
        ulong maxFuel,
        bool requireOutOfProcessIsolation = true)
    {
        if (string.IsNullOrWhiteSpace(moduleId) || string.IsNullOrWhiteSpace(wasmBinaryBase64) || string.IsNullOrWhiteSpace(entrypoint))
        {
            return new WasmSynapseExecutionResult(false, 0, maxFuel, "ModuleId, WasmBinaryBase64, and Entrypoint are required.");
        }

        byte[] binary;
        try
        {
            binary = Convert.FromBase64String(wasmBinaryBase64);
        }
        catch (FormatException)
        {
            return new WasmSynapseExecutionResult(false, 0, maxFuel, "Invalid base64 WasmBinaryBase64 payload.");
        }

        var request = new WasmSynapseExecutionRequest(moduleId, binary, entrypoint, maxFuel, requireOutOfProcessIsolation);
        return ExecuteGuarded(request, static meter =>
        {
            meter.ConsumeOrThrow(1UL);
            return 0d;
        });
    }
    public const ulong MaxAllowedFuel = 10_000_000UL;
    public const ulong InstantiationFuelCost = 10UL;
    public const int CanonicalFloat32NanBits = 0x7FC00000;
    public const long CanonicalFloat64NanBits = 0x7FF8000000000000L;

    private static ReadOnlySpan<byte> WasmMagic => [0x00, 0x61, 0x73, 0x6D];
    private static ReadOnlySpan<byte> WasmVersion1 => [0x01, 0x00, 0x00, 0x00];

    public static float CanonicalizeNanFloat32(float value)
        => float.IsNaN(value) ? BitConverter.Int32BitsToSingle(CanonicalFloat32NanBits) : value;

    public static double CanonicalizeNanFloat64(double value)
        => double.IsNaN(value) ? BitConverter.Int64BitsToDouble(CanonicalFloat64NanBits) : value;

    public static (bool IsValid, string? Error) ValidateModuleMagicAndFuel(
        ReadOnlySpan<byte> wasmBinary,
        ulong maxFuel)
    {
        if (wasmBinary.Length < 8)
        {
            return (false, "Wasm module is smaller than the 8-byte header.");
        }

        if (!wasmBinary[..4].SequenceEqual(WasmMagic))
        {
            return (false, "Invalid Wasm magic header; expected \\0asm.");
        }

        if (!wasmBinary.Slice(4, 4).SequenceEqual(WasmVersion1))
        {
            return (false, "Unsupported Wasm binary version; expected version 1.");
        }

        if (maxFuel == 0 || maxFuel > MaxAllowedFuel)
        {
            return (false, $"Fuel limit must be between 1 and {MaxAllowedFuel}.");
        }

        return (true, null);
    }

    public static WasmSynapseExecutionResult ExecuteGuarded(
        WasmSynapseExecutionRequest request,
        Func<WasmFuelMeter, double> sandboxInvoker)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sandboxInvoker);

        if (!request.RequireOutOfProcessIsolation)
        {
            return new WasmSynapseExecutionResult(
                false,
                0,
                request.MaxFuel,
                "In-kernel W^X/JIT execution is prohibited; out-of-process sandbox isolation is required.");
        }

        var (isValid, error) = ValidateModuleMagicAndFuel(request.WasmBinary.Span, request.MaxFuel);
        if (!isValid)
        {
            return new WasmSynapseExecutionResult(false, 0, request.MaxFuel, error);
        }

        var meter = new WasmFuelMeter(request.MaxFuel);
        try
        {
            meter.ConsumeOrThrow(InstantiationFuelCost);
            var rawOutput = sandboxInvoker(meter);
            return new WasmSynapseExecutionResult(
                true,
                meter.Consumed,
                meter.Remaining,
                null,
                CanonicalizeNanFloat64(rawOutput));
        }
        catch (WasmFuelExhaustedException ex)
        {
            return new WasmSynapseExecutionResult(false, meter.Consumed, meter.Remaining, ex.Message);
        }
    }
}
