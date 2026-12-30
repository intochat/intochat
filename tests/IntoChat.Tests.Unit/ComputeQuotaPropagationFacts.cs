using System.Net;
using System.Text;
using System.Text.Json;
using IntoChat.Invocation;
using IntoChat.Sdk.AI.Compute;
using IntoChat.Sdk.Orleans;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Assistant.Internal.Providers;
using IntoChat.Software.Calls.Internal;
using IntoChat.Software.Chat.Internal;
using IntoChat.Software.Settings.Internal.Panes;
using IntoChat.Software.UI.Contracts;
using IntoChat.Software.UI.Runtime.Shell.Usage;
using IntoChat.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace IntoChat.Tests.Unit;

public sealed class ComputeQuotaPropagationFacts
{
    [Fact]
    public void ParseSoftWarningHeaderExtractsUtilizationPeriodAndResetDate()
    {
        using var response = new HttpResponseMessage(HttpStatusCode.OK);
        response.Headers.Add(ComputeQuotaParser.QuotaWarningHeader, "soft-80");
        response.Headers.Add(ComputeQuotaParser.QuotaPeriodHeader, "2026-04");
        response.Headers.Add(ComputeQuotaParser.QuotaResetAtHeader, "2026-05-01T00:00:00Z");
        response.Headers.Add(ComputeQuotaParser.QuotaUtilizationHeader, "0.8420");

        var parsed = ComputeQuotaParser.TryParseResponseHeaders(response.Headers, out var notice);

        Assert.True(parsed);
        Assert.NotNull(notice);
        Assert.Equal(ComputeQuotaSeverity.SoftWarning, notice.Severity);
        Assert.Equal(ComputeQuotaSource.CloudAllowance, notice.Source);
        Assert.Equal(84, notice.UtilizationPercent);
        Assert.Equal("2026-04", notice.EffectivePeriodKey);
        Assert.Equal(new DateTimeOffset(2026, 5, 1, 0, 0, 0, TimeSpan.Zero), notice.ResetAt);

        var message = ComputeQuotaParser.FormatUserMessage(notice);
        Assert.Contains("84%", message, StringComparison.Ordinal);
        Assert.Contains("May 1, 2026", message, StringComparison.Ordinal);
        Assert.DoesNotContain("HTTP 402", message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ParseHttp402JsonBodyExtractsHardStopFallbackAndResetDate()
    {
        const string body = """
            {
              "error": "quota_exceeded",
              "message": "Monthly included compute allowance reached.",
              "fallback": "byo_key",
              "utilizationRatio": 1.04,
              "resetAt": "2026-06-01T00:00:00Z",
              "periodKey": "2026-05"
            }
            """;

        var parsed = ComputeQuotaParser.TryParseErrorPayload(402, body, headers: null, out var notice);

        Assert.True(parsed);
        Assert.NotNull(notice);
        Assert.Equal(ComputeQuotaSeverity.HardStop, notice.Severity);
        Assert.Equal("byo_key", notice.Fallback);
        Assert.Equal("2026-05", notice.EffectivePeriodKey);
        Assert.Equal(new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero), notice.ResetAt);

        var message = ComputeQuotaParser.FormatUserMessage(notice);
        Assert.Contains("Jun 1, 2026", message, StringComparison.Ordinal);
        Assert.DoesNotContain("HTTP 402", message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MonthlyComputeBudgetExceededExceptionMapsToPlainLanguageHardStop()
    {
        var ex = new MonthlyComputeBudgetExceededException(
            spentMicros: 52_000_000L,
            budgetMicros: 50_000_000L,
            resetAt: new DateTimeOffset(2026, 7, 1, 0, 0, 0, TimeSpan.Zero),
            periodKey: "2026-06");

        var parsed = ComputeQuotaParser.TryParseErrorText(
            ComputeQuotaParser.SerializeMarker(ex.Quota),
            out var notice);
        var parsedFromExceptionMessage = ComputeQuotaParser.TryParseErrorText(
            nameof(MonthlyComputeBudgetExceededException),
            out var noticeFromName);
        Assert.True(parsedFromExceptionMessage);
        Assert.NotNull(noticeFromName);
        Assert.Equal(ComputeQuotaSource.LocalMonthlyBudget, noticeFromName.Source);

        Assert.True(parsed);
        Assert.NotNull(notice);
        Assert.Equal(ComputeQuotaSeverity.HardStop, notice.Severity);
        Assert.Equal(ComputeQuotaSource.LocalMonthlyBudget, notice.Source);
        Assert.Equal(52_000_000L, notice.SpentMicros);
        Assert.Equal(50_000_000L, notice.BudgetMicros);

        var title = ComputeQuotaParser.FormatTitle(notice);
        var message = ComputeQuotaParser.FormatUserMessage(notice);
        Assert.DoesNotContain("MonthlyComputeBudgetExceededException", title, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("MonthlyComputeBudgetExceededException", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("HTTP 402", message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Jul 1, 2026", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task QuotaCapturingDelegatingHandlerCapturesSoftWarningAndHttp402IntoTracker()
    {
        var ct = TestContext.Current.CancellationToken;
        var tracker = new InMemoryComputeQuotaTracker();
        var captured = new List<ComputeQuotaNotice>();

        using var inner = new StubQuotaHttpHandler();
        using var handler = new QuotaCapturingDelegatingHandler(tracker) { InnerHandler = inner };
        using var client = new HttpClient(handler);

        using (tracker.BeginTurnCapture(captured.Add))
        {
            using var okResponse = await client.GetAsync(new Uri("https://cloud.intochat.test/soft"), ct);
            Assert.Equal(HttpStatusCode.OK, okResponse.StatusCode);

            var ex = await Assert.ThrowsAsync<ComputeQuotaExceededException>(
                () => client.GetAsync(new Uri("https://cloud.intochat.test/hard"), ct));
            Assert.Equal(ComputeQuotaSeverity.HardStop, ex.Quota.Severity);
            Assert.DoesNotContain("HTTP 402", ex.Message, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Equal(2, captured.Count);
        Assert.Equal(ComputeQuotaSeverity.SoftWarning, captured[0].Severity);
        Assert.Equal("2026-04", captured[0].EffectivePeriodKey);
        Assert.Equal(ComputeQuotaSeverity.HardStop, captured[1].Severity);
        Assert.Equal("byo_key", captured[1].Fallback);
        Assert.Equal(ComputeQuotaSeverity.HardStop, tracker.GetLatest()?.Severity);
    }

    [Fact]
    public async Task ChatScreenRendersDismissibleSoftWarningAndHardStopRecoveryCtas()
    {
        var softNotice = new ComputeQuotaNotice(
            ComputeQuotaSeverity.SoftWarning,
            ComputeQuotaSource.CloudAllowance,
            0.85d,
            ResetAt: new DateTimeOffset(2026, 5, 1, 0, 0, 0, TimeSpan.Zero),
            PeriodKey: "2026-04",
            Fallback: "byo_key",
            ErrorCode: "soft_warning");

        var state = new InMemoryPersistentState<ChatScreenState> { State = new ChatScreenState { ActiveQuota = softNotice } };
        var screen = new ChatScreen(state);

        var softView = ViewQuery.From(screen.Preview(state.State));
        softView.AssertContainsText("Approaching monthly cloud allowance (85%)");
        softView.AssertContainsText("May 1, 2026");
        softView.AssertContainsText("Upgrade plan");
        softView.AssertContainsText("Add BYO key");
        softView.AssertContainsText("Raise cap");
        softView.AssertDoesNotContainText("HTTP 402", StringComparison.OrdinalIgnoreCase);

        await screen.On(new ChatScreenDismissQuotaWarning());
        Assert.Equal("2026-04", state.State.DismissedSoftWarningPeriodKey);
        var dismissedView = ViewQuery.From(screen.Preview(state.State));
        dismissedView.AssertNoKey("banner:quota-soft-warning");

        // Hard stop is never suppressed by soft-warning dismissal and shows all 4 recovery CTAs.
        state.State = state.State with
        {
            ActiveQuota = new ComputeQuotaNotice(
                ComputeQuotaSeverity.HardStop,
                ComputeQuotaSource.CloudAllowance,
                1.0d,
                ResetAt: new DateTimeOffset(2026, 5, 1, 0, 0, 0, TimeSpan.Zero),
                PeriodKey: "2026-04",
                Fallback: "byo_key",
                ErrorCode: "quota_exceeded"),
        };

        var hardView = ViewQuery.From(screen.Preview(state.State));
        hardView.AssertHasKey("banner:quota-hard-stop");
        hardView.AssertContainsText("Upgrade plan");
        hardView.AssertContainsText("Add BYO key");
        hardView.AssertContainsText("Raise cap");
        hardView.AssertContainsText("Switch to local");
        hardView.AssertDoesNotContainText("HTTP 402", StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CallsScreenRendersPlainLanguageQuotaRecoveryWithoutRawHttp402()
    {
        var state = new InMemoryPersistentState<CallsScreenState> { State = new CallsScreenState() };
        var screen = new CallsScreen(state);

        var syncPayload = JsonSerializer.Serialize(new
        {
            phase = "idle",
            error = "HTTP 402 Payment Required",
            quotaCode = "quota_exceeded",
            fallback = "byo_key",
            utilizationRatio = 1.0,
            resetAt = "2026-08-01T00:00:00Z",
            periodKey = "2026-07",
        });

        await screen.On(new CallsSyncMediaState(syncPayload));

        var view = ViewQuery.From(screen.Render());
        view.AssertContainsText("Monthly cloud compute allowance reached");
        view.AssertContainsText("Aug 1, 2026");
        view.AssertContainsText("Upgrade plan");
        view.AssertContainsText("Add BYO key");
        view.AssertContainsText("Switch Model");
        view.AssertContainsText("Retry");
        view.AssertDoesNotContainText("HTTP 402", StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void UsageAppSurfacesApproachingCapWarningResetDateAndRecoveryCtas()
    {
        var state = new InMemoryPersistentState<UsageAppState>
        {
            State = new UsageAppState(
                SpentMicros: 8_500_000L,
                FormattedUsd: "$8.50",
                Status: "Total: $8.50 / $10.00.",
                Rows: [],
                MonthlyBudgetMicros: 10_000_000L,
                BudgetExceeded: false,
                PeriodResetAt: new DateTimeOffset(2026, 9, 1, 0, 0, 0, TimeSpan.Zero)),
        };

        var app = new UsageApp(state, NullLogger<UsageApp>.Instance);
        var view = ViewQuery.From(app.Render());

        view.AssertContainsText("Approaching Cap (85%)");
        view.AssertContainsText("Sep 1, 2026");
        view.AssertContainsText("Upgrade plan");
        view.AssertContainsText("Add BYO key");
        view.AssertContainsText("Raise cap to");
        view.AssertDoesNotContainText("HTTP 402", StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AiProvidersScreenRendersPlanQuotaAndBillingSection()
    {
        var notice = new ComputeQuotaNotice(
            ComputeQuotaSeverity.SoftWarning,
            ComputeQuotaSource.CloudAllowance,
            0.82d,
            ResetAt: new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero),
            PeriodKey: "2026-09",
            Fallback: "byo_key",
            ErrorCode: "soft_warning");

        var state = new InMemoryPersistentState<AiProvidersState>
        {
            State = new AiProvidersState
            {
                ActiveQuota = notice,
                QuotaResetAt = notice.ResetAt,
            },
        };

        var screen = new AiProvidersScreen(state);
        var view = ViewQuery.From(screen.Preview(state.State));

        var section = view.Find("section:plan-quota-billing");
        section.AssertContainsText("Plan, Quota & Billing");
        section.AssertContainsText("Approaching Cap (82%)");
        section.AssertContainsText("Oct 1, 2026");
        section.AssertContainsText("Upgrade plan");
        section.AssertContainsText("Add BYO key");
        section.AssertContainsText("Manage spend cap");
        view.AssertDoesNotContainText("HTTP 402", StringComparison.OrdinalIgnoreCase);
    }

    private sealed class StubQuotaHttpHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri?.AbsolutePath.EndsWith("/soft", StringComparison.Ordinal) == true)
            {
                var ok = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"id":"chatcmpl-1","softWarningReached":true,"utilizationRatio":0.82,"periodKey":"2026-04","resetAt":"2026-05-01T00:00:00Z"}""", Encoding.UTF8, "application/json"),
                };
                ok.Headers.Add(ComputeQuotaParser.QuotaWarningHeader, "soft-80");
                ok.Headers.Add(ComputeQuotaParser.QuotaPeriodHeader, "2026-04");
                ok.Headers.Add(ComputeQuotaParser.QuotaResetAtHeader, "2026-05-01T00:00:00Z");
                ok.Headers.Add(ComputeQuotaParser.QuotaUtilizationHeader, "0.8200");
                return Task.FromResult(ok);
            }

            var pay = new HttpResponseMessage(HttpStatusCode.PaymentRequired)
            {
                Content = new StringContent("""{"error":"quota_exceeded","fallback":"byo_key","utilizationRatio":1.0,"periodKey":"2026-04","resetAt":"2026-05-01T00:00:00Z"}""", Encoding.UTF8, "application/json"),
            };
            pay.Headers.Add(ComputeQuotaParser.QuotaWarningHeader, "hard-100");
            pay.Headers.Add(ComputeQuotaParser.QuotaPeriodHeader, "2026-04");
            pay.Headers.Add(ComputeQuotaParser.QuotaResetAtHeader, "2026-05-01T00:00:00Z");
            return Task.FromResult(pay);
        }
    }
}
