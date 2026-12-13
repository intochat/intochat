namespace IntoChat.OS.Host.Boot;

public enum SovereignBootMode
{
    DesktopHost = 0,
    Ephemeral = 1,
    Portable = 2,
    Installed = 3,
    Installer = 4,
}

public sealed record KernelCmdline(
    SovereignBootMode Mode,
    string? ActiveSlot,
    string? VerityRootHash,
    bool Pid1Requested);

/// <summary>
/// Allocation-bounded, regex-free parser for Linux <c>/proc/cmdline</c> and process startup flags.
/// Fails closed when <c>--pid1</c> is requested with malformed quotes, duplicate conflicting boot modes,
/// or an unrecognized <c>intochat.mode=</c> value.
/// </summary>
public static class KernelCmdlineParser
{
    public const string ModePrefix = "intochat.mode=";
    public const string SlotPrefix = "intochat.slot=";
    public const string VerityPrefix = "intochat.verity_roothash=";
    public const string FallbackVerityPrefix = "roothash=";
    public const string Pid1Flag = "--pid1";

    public static KernelCmdline Parse(string rawCmdline, ReadOnlySpan<string> processArgs)
    {
        var pid1Requested = false;
        SovereignBootMode? argMode = null;

        for (var i = 0; i < processArgs.Length; i++)
        {
            var arg = processArgs[i];
            if (string.IsNullOrWhiteSpace(arg))
            {
                continue;
            }

            var trimmed = arg.AsSpan().Trim();
            if (trimmed.Equals(Pid1Flag, StringComparison.Ordinal))
            {
                pid1Requested = true;
            }
            else if (trimmed.StartsWith("--intochat.mode=", StringComparison.Ordinal))
            {
                argMode = ParseModeToken(trimmed["--intochat.mode=".Length..], failClosed: true);
            }
        }

        SovereignBootMode? cmdlineMode = null;
        string? activeSlot = null;
        string? verityRootHash = null;
        var modeSeenCount = 0;

        if (!string.IsNullOrWhiteSpace(rawCmdline))
        {
            var span = rawCmdline.AsSpan();
            var idx = 0;

            while (idx < span.Length)
            {
                while (idx < span.Length && char.IsWhiteSpace(span[idx]))
                {
                    idx++;
                }

                if (idx >= span.Length)
                {
                    break;
                }

                var token = ReadNextToken(span, ref idx, pid1Requested);
                if (token.IsEmpty)
                {
                    continue;
                }

                if (token.Equals("init=/sbin/init", StringComparison.Ordinal)
                    || token.Equals("--pid1", StringComparison.Ordinal))
                {
                    // Explicit kernel init token; pid1Requested remains governed by --pid1 process flag or PID==1 runtime check.
                }

                if (token.StartsWith(ModePrefix, StringComparison.Ordinal))
                {
                    modeSeenCount++;
                    var rawMode = StripQuotes(token[ModePrefix.Length..], pid1Requested);
                    var parsed = ParseModeToken(rawMode, failClosed: true);
                    if (pid1Requested && modeSeenCount > 1 && cmdlineMode.HasValue && cmdlineMode.Value != parsed)
                    {
                        throw new InvalidOperationException("Conflicting duplicate intochat.mode= parameters detected under --pid1.");
                    }

                    cmdlineMode = parsed;
                }
                else if (token.StartsWith(SlotPrefix, StringComparison.Ordinal))
                {
                    var rawSlot = StripQuotes(token[SlotPrefix.Length..], pid1Requested);
                    activeSlot = ValidateSlot(rawSlot, pid1Requested);
                }
                else if (token.StartsWith(VerityPrefix, StringComparison.Ordinal))
                {
                    var rawHash = StripQuotes(token[VerityPrefix.Length..], pid1Requested);
                    verityRootHash = ValidateHexDigest(rawHash, pid1Requested);
                }
                else if (verityRootHash is null && token.StartsWith(FallbackVerityPrefix, StringComparison.Ordinal))
                {
                    var rawHash = StripQuotes(token[FallbackVerityPrefix.Length..], pid1Requested);
                    verityRootHash = ValidateHexDigest(rawHash, pid1Requested);
                }
            }
        }

        var effectiveMode = argMode ?? cmdlineMode;
        if (effectiveMode is null)
        {
            if (pid1Requested)
            {
                throw new InvalidOperationException("PID 1 startup requires an explicit valid intochat.mode= kernel parameter.");
            }

            effectiveMode = SovereignBootMode.DesktopHost;
        }

        return new KernelCmdline(effectiveMode.Value, activeSlot, verityRootHash, pid1Requested);
    }

    public static bool TryParseMode(ReadOnlySpan<char> value, out SovereignBootMode mode)
    {
        var trimmed = value.Trim();
        if (trimmed.Equals("desktop", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("desktop-host", StringComparison.OrdinalIgnoreCase))
        {
            mode = SovereignBootMode.DesktopHost;
            return true;
        }

        if (trimmed.Equals("ephemeral", StringComparison.OrdinalIgnoreCase))
        {
            mode = SovereignBootMode.Ephemeral;
            return true;
        }

        if (trimmed.Equals("portable", StringComparison.OrdinalIgnoreCase))
        {
            mode = SovereignBootMode.Portable;
            return true;
        }

        if (trimmed.Equals("installed", StringComparison.OrdinalIgnoreCase))
        {
            mode = SovereignBootMode.Installed;
            return true;
        }

        if (trimmed.Equals("installer", StringComparison.OrdinalIgnoreCase))
        {
            mode = SovereignBootMode.Installer;
            return true;
        }

        mode = default;
        return false;
    }

    public static string ToToken(this SovereignBootMode mode) => mode switch
    {
        SovereignBootMode.DesktopHost => "desktop",
        SovereignBootMode.Ephemeral => "ephemeral",
        SovereignBootMode.Portable => "portable",
        SovereignBootMode.Installed => "installed",
        SovereignBootMode.Installer => "installer",
        _ => throw new ArgumentOutOfRangeException(nameof(mode)),
    };

    private static SovereignBootMode ParseModeToken(ReadOnlySpan<char> raw, bool failClosed)
    {
        if (TryParseMode(raw, out var mode) && mode != SovereignBootMode.DesktopHost)
        {
            return mode;
        }

        if (TryParseMode(raw, out var desktop) && desktop == SovereignBootMode.DesktopHost)
        {
            return desktop;
        }

        if (failClosed)
        {
            throw new InvalidOperationException("Unrecognized intochat.mode value on kernel command line.");
        }

        return SovereignBootMode.DesktopHost;
    }

    private static ReadOnlySpan<char> ReadNextToken(ReadOnlySpan<char> input, ref int index, bool failOnUnterminatedQuote)
    {
        var start = index;
        var inQuotes = false;

        while (index < input.Length)
        {
            var c = input[index];
            if (c == '"')
            {
                inQuotes = !inQuotes;
                index++;
                continue;
            }

            if (!inQuotes && char.IsWhiteSpace(c))
            {
                break;
            }

            index++;
        }

        if (inQuotes)
        {
            throw new InvalidOperationException("Malformed kernel command line: unterminated double quote.");
        }

        _ = failOnUnterminatedQuote;
        return input[start..index];
    }

    private static ReadOnlySpan<char> StripQuotes(ReadOnlySpan<char> value, bool strict)
    {
        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
        {
            return value[1..^1];
        }

        if (strict && value.Contains('"'))
        {
            throw new InvalidOperationException("Malformed quoted parameter value in kernel command line.");
        }

        return value;
    }

    private static string? ValidateSlot(ReadOnlySpan<char> raw, bool strict)
    {
        var trimmed = raw.Trim();
        if (trimmed.Equals("a", StringComparison.OrdinalIgnoreCase))
        {
            return "a";
        }

        if (trimmed.Equals("b", StringComparison.OrdinalIgnoreCase))
        {
            return "b";
        }

        if (strict)
        {
            throw new InvalidOperationException("Invalid intochat.slot value; expected 'a' or 'b'.");
        }

        return null;
    }

    private static string? ValidateHexDigest(ReadOnlySpan<char> raw, bool strict)
    {
        var trimmed = raw.Trim();
        if (trimmed.Length == 64)
        {
            var allHex = true;
            for (var i = 0; i < trimmed.Length; i++)
            {
                if (!Uri.IsHexDigit(trimmed[i]))
                {
                    allHex = false;
                    break;
                }
            }

            if (allHex)
            {
                return trimmed.ToString().ToLowerInvariant();
            }
        }

        if (strict)
        {
            throw new InvalidOperationException("Invalid dm-verity root hash; expected 64-character SHA-256 hex digest.");
        }

        return null;
    }
}
