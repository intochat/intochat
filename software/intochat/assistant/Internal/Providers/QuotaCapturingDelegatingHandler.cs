using System.Net;
using IntoChat.Sdk.AI.Compute;

namespace IntoChat.Software.Assistant.Internal.Providers;

internal sealed class QuotaCapturingDelegatingHandler(IComputeQuotaTracker tracker) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.PaymentRequired)
        {
            string? body = null;
            try
            {
                body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ = ex;
            }

            if (ComputeQuotaParser.TryParseErrorPayload((int)response.StatusCode, body, response.Headers, out var hardNotice)
                && hardNotice is not null)
            {
                tracker.RecordNotice(null, hardNotice);
                response.Dispose();
                throw new ComputeQuotaExceededException(hardNotice);
            }

            var fallbackNotice = new ComputeQuotaNotice(
                ComputeQuotaSeverity.HardStop,
                ComputeQuotaSource.CloudAllowance,
                1.0d,
                Fallback: "byo_key",
                ErrorCode: "quota_exceeded");
            tracker.RecordNotice(null, fallbackNotice);
            response.Dispose();
            throw new ComputeQuotaExceededException(fallbackNotice);
        }

        if (ComputeQuotaParser.TryParseResponseHeaders(response.Headers, out var headerNotice)
            && headerNotice is not null)
        {
            tracker.RecordNotice(null, headerNotice);
        }

        return response;
    }
}
