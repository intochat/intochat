using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Orleans;

namespace IntoChat.Sdk.AI.Compute;

public enum ComputeQuotaSeverity
{
    None = 0,
    SoftWarning = 1,
    HardStop = 2,
}

public enum ComputeQuotaSource
{
    CloudAllowance = 0,
    LocalMonthlyBudget = 1,
}

[GenerateSerializer, Immutable, Alias("os.ai.quota-notice")]
public sealed record ComputeQuotaNotice(
    [property: Id(0)] ComputeQuotaSeverity Severity,
    [property: Id(1)] ComputeQuotaSource Source,
    [property: Id(2)] double UtilizationRatio,
    [property: Id(3)] DateTimeOffset? ResetAt = null,
    [property: Id(4)] string? PeriodKey = null,
    [property: Id(5)] string? Fallback = null,
    [property: Id(6)] string? ErrorCode = null,
    [property: Id(7)] long? SpentMicros = null,
    [property: Id(8)] long? BudgetMicros = null)
{
    public const double SoftWarningThreshold = 0.80d;
    public const double HardStopThreshold = 1.00d;

    [JsonIgnore]
    public bool IsSoftWarning => Severity == ComputeQuotaSeverity.SoftWarning;

    [JsonIgnore]
    public bool IsHardStop => Severity == ComputeQuotaSeverity.HardStop;

    [JsonIgnore]
    public int UtilizationPercent => (int)Math.Clamp(Math.Round(UtilizationRatio * 100d), 0d, 100d);

    [JsonIgnore]
    public string EffectivePeriodKey =>
        !string.IsNullOrWhiteSpace(PeriodKey)
            ? PeriodKey.Trim()
            : ResetAt is { } r
                ? r.ToUniversalTime().AddMonths(-1).ToString("yyyy-MM", CultureInfo.InvariantCulture)
                : "current";

    public string FormatResetDate()
    {
        if (ResetAt is { } resetAt)
        {
            return resetAt.ToUniversalTime().ToString("MMM d, yyyy", CultureInfo.InvariantCulture);
        }

        if (ComputeQuotaParser.TryDeriveResetAt(PeriodKey) is { } derived)
        {
            return derived.ToUniversalTime().ToString("MMM d, yyyy", CultureInfo.InvariantCulture);
        }

        return "the start of next billing period";
    }
}

public class ComputeQuotaExceededException : InvalidOperationException
{
    public ComputeQuotaExceededException(ComputeQuotaNotice quota, Exception? innerException = null)
        : base(ComputeQuotaParser.FormatUserMessage(quota), innerException)
        => Quota = quota ?? throw new ArgumentNullException(nameof(quota));

    public ComputeQuotaNotice Quota { get; }
}

public sealed class MonthlyComputeBudgetExceededException : ComputeQuotaExceededException
{
    public MonthlyComputeBudgetExceededException(
        long spentMicros,
        long budgetMicros,
        DateTimeOffset? resetAt = null,
        string? periodKey = null,
        Exception? innerException = null)
        : base(
            new ComputeQuotaNotice(
                ComputeQuotaSeverity.HardStop,
                ComputeQuotaSource.LocalMonthlyBudget,
                budgetMicros > 0 ? (double)spentMicros / budgetMicros : 1.0d,
                resetAt ?? ComputeQuotaParser.TryDeriveResetAt(periodKey),
                periodKey,
                Fallback: "byo_key",
                ErrorCode: "monthly_budget_exceeded",
                SpentMicros: spentMicros,
                BudgetMicros: budgetMicros),
            innerException)
    {
    }
}

public interface IComputeQuotaTracker
{
    void RecordNotice(BrainId? brain, ComputeQuotaNotice notice);

    ComputeQuotaNotice? GetLatest(BrainId? brain = null);

    IDisposable BeginTurnCapture(Action<ComputeQuotaNotice> onNotice);
}

public sealed class InMemoryComputeQuotaTracker : IComputeQuotaTracker
{
    private const string DefaultKey = "__default__";
    private readonly ConcurrentDictionary<string, ComputeQuotaNotice> _latestByBrain = new(StringComparer.Ordinal);
    private static readonly AsyncLocal<Action<ComputeQuotaNotice>?> TurnCapture = new();

    public void RecordNotice(BrainId? brain, ComputeQuotaNotice notice)
    {
        ArgumentNullException.ThrowIfNull(notice);
        var key = brain is { Value.Length: > 0 } b ? b.Value : DefaultKey;
        _latestByBrain[key] = notice;
        _latestByBrain[DefaultKey] = notice;
        TurnCapture.Value?.Invoke(notice);
    }

    public ComputeQuotaNotice? GetLatest(BrainId? brain = null)
    {
        if (brain is { Value.Length: > 0 } b && _latestByBrain.TryGetValue(b.Value, out var scoped))
        {
            return scoped;
        }

        return _latestByBrain.TryGetValue(DefaultKey, out var fallback) ? fallback : null;
    }

    public IDisposable BeginTurnCapture(Action<ComputeQuotaNotice> onNotice)
    {
        ArgumentNullException.ThrowIfNull(onNotice);
        var previous = TurnCapture.Value;
        TurnCapture.Value = onNotice;
        return new Scope(previous);
    }

    private sealed class Scope(Action<ComputeQuotaNotice>? previous) : IDisposable
    {
        public void Dispose() => TurnCapture.Value = previous;
    }
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ComputeQuotaNotice))]
internal sealed partial class ComputeQuotaJsonContext : JsonSerializerContext;

public static class ComputeQuotaParser
{
    public const string QuotaWarningHeader = "X-IntoChat-Quota-Warning";
    public const string QuotaResetAtHeader = "X-IntoChat-Quota-Reset-At";
    public const string QuotaPeriodHeader = "X-IntoChat-Quota-Period";
    public const string QuotaUtilizationHeader = "X-IntoChat-Quota-Utilization";
    public const string QuotaMarkerPrefix = "quota_notice:";

    public static DateTimeOffset? TryDeriveResetAt(string? periodKey)
    {
        if (string.IsNullOrWhiteSpace(periodKey))
        {
            return null;
        }

        if (DateTimeOffset.TryParseExact(
                periodKey.Trim(),
                "yyyy-MM",
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var start))
        {
            return new DateTimeOffset(start.Year, start.Month, 1, 0, 0, 0, TimeSpan.Zero).AddMonths(1);
        }

        return null;
    }

    public static bool TryParseResponseHeaders(HttpResponseHeaders? headers, out ComputeQuotaNotice? notice)
    {
        notice = null;
        if (headers is null)
        {
            return false;
        }

        if (!TryGetHeader(headers, QuotaWarningHeader, out var warning) || string.IsNullOrWhiteSpace(warning))
        {
            return false;
        }

        var normalized = warning.Trim().ToLowerInvariant();
        var severity = normalized switch
        {
            "hard-100" => ComputeQuotaSeverity.HardStop,
            "soft-80" => ComputeQuotaSeverity.SoftWarning,
            _ => ComputeQuotaSeverity.None,
        };
        if (severity == ComputeQuotaSeverity.None)
        {
            return false;
        }

        var ratio = severity == ComputeQuotaSeverity.HardStop
            ? ComputeQuotaNotice.HardStopThreshold
            : ComputeQuotaNotice.SoftWarningThreshold;
        if (TryGetHeader(headers, QuotaUtilizationHeader, out var ratioText)
            && double.TryParse(ratioText, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedRatio))
        {
            ratio = Math.Max(0d, parsedRatio);
        }

        TryGetHeader(headers, QuotaPeriodHeader, out var periodKey);
        var resetAt = TryGetHeader(headers, QuotaResetAtHeader, out var resetText)
            && DateTimeOffset.TryParse(resetText, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsedReset)
            ? parsedReset.ToUniversalTime()
            : TryDeriveResetAt(periodKey);

        notice = new ComputeQuotaNotice(
            severity,
            ComputeQuotaSource.CloudAllowance,
            ratio,
            resetAt,
            string.IsNullOrWhiteSpace(periodKey) ? null : periodKey.Trim(),
            Fallback: "byo_key",
            ErrorCode: severity == ComputeQuotaSeverity.HardStop ? "quota_exceeded" : "soft_warning");
        return true;
    }

    public static bool TryParseErrorPayload(
        int statusCode,
        string? responseBody,
        HttpResponseHeaders? headers,
        out ComputeQuotaNotice? notice)
    {
        notice = null;
        TryParseResponseHeaders(headers, out var headerNotice);

        string? errorCode = null;
        string? fallback = null;
        double? ratio = null;
        DateTimeOffset? resetAt = null;
        string? periodKey = null;

        if (!string.IsNullOrWhiteSpace(responseBody))
        {
            try
            {
                using var doc = JsonDocument.Parse(responseBody);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    var root = doc.RootElement;
                    errorCode = TryReadString(root, "error") ?? TryReadString(root, "message");
                    fallback = TryReadString(root, "fallback");
                    ratio = TryReadDouble(root, "utilizationRatio");
                    periodKey = TryReadString(root, "periodKey");
                    if (TryReadString(root, "resetAt") is { Length: > 0 } resetStr
                        && DateTimeOffset.TryParse(resetStr, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsedReset))
                    {
                        resetAt = parsedReset.ToUniversalTime();
                    }
                }
            }
            catch (JsonException)
            {
            }
        }

        var isQuotaError = statusCode == (int)HttpStatusCode.PaymentRequired
            || string.Equals(errorCode, "quota_exceeded", StringComparison.OrdinalIgnoreCase)
            || string.Equals(errorCode, "monthly_budget_exceeded", StringComparison.OrdinalIgnoreCase)
            || headerNotice is { IsHardStop: true };
        if (!isQuotaError)
        {
            return false;
        }

        var effectivePeriod = periodKey ?? headerNotice?.PeriodKey;
        var effectiveReset = resetAt ?? headerNotice?.ResetAt ?? TryDeriveResetAt(effectivePeriod);
        var effectiveRatio = ratio ?? headerNotice?.UtilizationRatio ?? 1.0d;
        var source = string.Equals(errorCode, "monthly_budget_exceeded", StringComparison.OrdinalIgnoreCase)
            ? ComputeQuotaSource.LocalMonthlyBudget
            : ComputeQuotaSource.CloudAllowance;

        notice = new ComputeQuotaNotice(
            ComputeQuotaSeverity.HardStop,
            source,
            effectiveRatio,
            effectiveReset,
            effectivePeriod,
            Fallback: string.IsNullOrWhiteSpace(fallback) ? "byo_key" : fallback.Trim(),
            ErrorCode: string.IsNullOrWhiteSpace(errorCode) ? "quota_exceeded" : errorCode.Trim());
        return true;
    }

    public static bool TryParseSuccessPayload(string? responseBody, out ComputeQuotaNotice? notice)
    {
        notice = null;
        if (string.IsNullOrWhiteSpace(responseBody))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(responseBody);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            var root = doc.RootElement;
            var softWarning = root.TryGetProperty("softWarningReached", out var sw) && sw.ValueKind == JsonValueKind.True;
            var hardStop = root.TryGetProperty("hardStopReached", out var hs) && hs.ValueKind == JsonValueKind.True;
            if (!softWarning && !hardStop)
            {
                return false;
            }

            var ratio = TryReadDouble(root, "utilizationRatio")
                ?? (hardStop ? ComputeQuotaNotice.HardStopThreshold : ComputeQuotaNotice.SoftWarningThreshold);
            var periodKey = TryReadString(root, "periodKey");
            var resetAt = TryReadString(root, "resetAt") is { Length: > 0 } resetStr
                && DateTimeOffset.TryParse(resetStr, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsedReset)
                ? parsedReset.ToUniversalTime()
                : TryDeriveResetAt(periodKey);

            notice = new ComputeQuotaNotice(
                hardStop ? ComputeQuotaSeverity.HardStop : ComputeQuotaSeverity.SoftWarning,
                ComputeQuotaSource.CloudAllowance,
                ratio,
                resetAt,
                periodKey,
                Fallback: "byo_key",
                ErrorCode: hardStop ? "quota_exceeded" : "soft_warning");
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static bool TryFromException(Exception? ex, out ComputeQuotaNotice? notice)
    {
        notice = null;
        for (var cur = ex; cur is not null; cur = cur.InnerException)
        {
            if (cur is ComputeQuotaExceededException quotaEx)
            {
                notice = quotaEx.Quota;
                return true;
            }

            if (cur is HttpRequestException httpEx && httpEx.StatusCode == HttpStatusCode.PaymentRequired)
            {
                notice = new ComputeQuotaNotice(
                    ComputeQuotaSeverity.HardStop,
                    ComputeQuotaSource.CloudAllowance,
                    1.0d,
                    Fallback: "byo_key",
                    ErrorCode: "quota_exceeded");
                return true;
            }

            if (TryParseErrorText(cur.Message, out notice))
            {
                return true;
            }
        }

        return false;
    }

    public static bool TryParseErrorText(string? rawError, out ComputeQuotaNotice? notice)
    {
        notice = null;
        if (string.IsNullOrWhiteSpace(rawError))
        {
            return false;
        }

        var trimmed = rawError.Trim();
        if (trimmed.StartsWith(QuotaMarkerPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var json = trimmed[QuotaMarkerPrefix.Length..];
            try
            {
                notice = JsonSerializer.Deserialize(json, ComputeQuotaJsonContext.Default.ComputeQuotaNotice);
                if (notice is not null)
                {
                    return true;
                }
            }
            catch (JsonException)
            {
            }
        }

        if (trimmed.StartsWith('{') && TryParseErrorPayload(0, trimmed, null, out notice))
        {
            return true;
        }

        if (trimmed.Contains("MonthlyComputeBudgetExceededException", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("ComputeQuotaExceededException", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("monthly_budget_exceeded", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("monthly compute budget", StringComparison.OrdinalIgnoreCase))
        {
            notice = new ComputeQuotaNotice(
                ComputeQuotaSeverity.HardStop,
                ComputeQuotaSource.LocalMonthlyBudget,
                1.0d,
                Fallback: "byo_key",
                ErrorCode: "monthly_budget_exceeded");
            return true;
        }

        if (trimmed.Contains("quota_exceeded", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("HTTP 402", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("402 Payment Required", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("Status: 402", StringComparison.OrdinalIgnoreCase))
        {
            notice = new ComputeQuotaNotice(
                ComputeQuotaSeverity.HardStop,
                ComputeQuotaSource.CloudAllowance,
                1.0d,
                Fallback: "byo_key",
                ErrorCode: "quota_exceeded");
            return true;
        }

        return false;
    }

    public static string SerializeMarker(ComputeQuotaNotice notice)
    {
        ArgumentNullException.ThrowIfNull(notice);
        return QuotaMarkerPrefix + JsonSerializer.Serialize(notice, ComputeQuotaJsonContext.Default.ComputeQuotaNotice);
    }

    public static string FormatTitle(ComputeQuotaNotice notice)
    {
        ArgumentNullException.ThrowIfNull(notice);
        return (notice.Severity, notice.Source) switch
        {
            (ComputeQuotaSeverity.SoftWarning, ComputeQuotaSource.LocalMonthlyBudget) =>
                $"Approaching monthly spend cap ({notice.UtilizationPercent}%)",
            (ComputeQuotaSeverity.SoftWarning, _) =>
                $"Approaching monthly cloud allowance ({notice.UtilizationPercent}%)",
            (ComputeQuotaSeverity.HardStop, ComputeQuotaSource.LocalMonthlyBudget) =>
                "Monthly compute spend cap reached",
            _ => "Monthly cloud compute allowance reached",
        };
    }

    public static string FormatUserMessage(ComputeQuotaNotice notice)
    {
        ArgumentNullException.ThrowIfNull(notice);
        var resetLabel = notice.FormatResetDate();
        return (notice.Severity, notice.Source) switch
        {
            (ComputeQuotaSeverity.SoftWarning, ComputeQuotaSource.LocalMonthlyBudget) =>
                $"You have used {notice.UtilizationPercent}% of your local monthly spend cap. Your cap resets on {resetLabel}. Upgrade your plan, add a personal API key, or raise your cap to avoid interruption.",
            (ComputeQuotaSeverity.SoftWarning, _) =>
                $"You have used {notice.UtilizationPercent}% of your monthly IntoChat Cloud allowance. Allowance resets on {resetLabel}. Upgrade your plan, add a BYO API key, or adjust your spend cap to keep working without interruption.",
            (ComputeQuotaSeverity.HardStop, ComputeQuotaSource.LocalMonthlyBudget) =>
                $"Your local monthly compute spend cap has been reached and resets on {resetLabel}. Raise your cap, add a BYO API key, upgrade your plan, or switch to a local on-device model to continue right away.",
            _ =>
                $"Your monthly IntoChat Cloud compute allowance has been reached and resets on {resetLabel}. Upgrade your plan, add a BYO API key, raise your cap, or switch to a local on-device model to continue right away.",
        };
    }

    private static bool TryGetHeader(HttpResponseHeaders headers, string name, out string value)
    {
        if (headers.TryGetValues(name, out var values))
        {
            foreach (var v in values)
            {
                if (!string.IsNullOrWhiteSpace(v))
                {
                    value = v.Trim();
                    return true;
                }
            }
        }

        value = string.Empty;
        return false;
    }

    private static string? TryReadString(JsonElement obj, string propertyName)
        => obj.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;

    private static double? TryReadDouble(JsonElement obj, string propertyName)
        => obj.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetDouble(out var d)
            ? d
            : null;
}
