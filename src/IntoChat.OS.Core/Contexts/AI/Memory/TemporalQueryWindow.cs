namespace IntoChat.OS.Modules.AI.Memory;

internal readonly record struct TemporalQueryWindow(DateTimeOffset? From, DateTimeOffset? To, bool IsTemporal)
{
    public static TemporalQueryWindow None => new(null, null, false);

    public static TemporalQueryWindow Infer(string? query, DateTimeOffset nowUtc)
    {
        if (string.IsNullOrWhiteSpace(query)) { return None; }
        var lower = query.ToLowerInvariant();
        var startOfToday = new DateTimeOffset(nowUtc.Year, nowUtc.Month, nowUtc.Day, 0, 0, 0, TimeSpan.Zero);

        if (lower.Contains("today", StringComparison.Ordinal) || lower.Contains("сегодня", StringComparison.Ordinal))
        {
            return new(startOfToday.AddHours(-6), nowUtc.AddHours(6), true);
        }

        if (lower.Contains("yesterday", StringComparison.Ordinal) || lower.Contains("вчера", StringComparison.Ordinal))
        {
            return new(startOfToday.AddDays(-1).AddHours(-6), startOfToday.AddHours(6), true);
        }

        if (lower.Contains("this week", StringComparison.Ordinal)
            || lower.Contains("last week", StringComparison.Ordinal)
            || lower.Contains("на этой неделе", StringComparison.Ordinal)
            || lower.Contains("на прошлой неделе", StringComparison.Ordinal))
        {
            return new(startOfToday.AddDays(-10), nowUtc.AddHours(6), true);
        }

        return None;
    }

    public string NormalizeRecallQuery(string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) { return string.Empty; }
        return IsTemporal ? query.Trim() + " call conversation summary discussed" : query.Trim();
    }
}
