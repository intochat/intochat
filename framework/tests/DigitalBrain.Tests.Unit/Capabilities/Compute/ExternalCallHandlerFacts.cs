using System.Net;
using DigitalBrain.Capabilities.Compute;

namespace DigitalBrain.Capabilities.Compute.Tests.Unit;

public sealed class ExternalCallHandlerFacts
{
    [Fact]
    public async Task HandlerBeginsAndCompletesAnExternalCall()
    {
        var ct = TestContext.Current.CancellationToken;
        var registry = new ModulePriceListRegistry(
            [new ModulePriceListRegistration("gmail", typeof(DummyPriceList), [new ExternalOperationDescriptor("gmail.messages.list", "google", "request")])]);
        var meter = new FakeCostMeter();
        var accessor = new FakeContextAccessor("trace-1");

        using var okResponse = await SendExternalRequestAsync(meter, registry, accessor, HttpStatusCode.OK, "inv-1", new CostSubject(App: "mail"), ct);
        Assert.Equal(HttpStatusCode.OK, okResponse.StatusCode);
        Assert.Equal(("gmail.messages.list", "inv-1"), (meter.Begun[0].Operation, meter.Begun[0].InvocationId));
        var okCompleted = Assert.Single(meter.Completed);
        Assert.Equal((ExternalCallOutcomeKind.Succeeded, 200), (okCompleted.Outcome.Kind, okCompleted.Outcome.HttpStatusCode));
        Assert.Equal(ExternalAccountingStatus.Settled, okResponse.GetExternalAccounting()!.Status);

        meter.Reset();
        using var failResponse = await SendExternalRequestAsync(meter, registry, accessor, HttpStatusCode.InternalServerError, "inv-2", null, ct);
        Assert.Equal(HttpStatusCode.InternalServerError, failResponse.StatusCode);
        var failCompleted = Assert.Single(meter.Completed);
        Assert.Equal((ExternalCallOutcomeKind.HttpFailed, 500), (failCompleted.Outcome.Kind, failCompleted.Outcome.HttpStatusCode));
    }

    private static async Task<HttpResponseMessage> SendExternalRequestAsync(
        FakeCostMeter meter, ModulePriceListRegistry registry, FakeContextAccessor accessor,
        HttpStatusCode status, string invocationId, CostSubject? subject, CancellationToken ct)
    {
        using var transport = new StubTransport(status);
        using var handler = new ExternalCallHandler(meter, registry, accessor) { InnerHandler = transport };
        using var client = new HttpClient(handler);
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.example.test/messages");
        request.SetExternalCall(new ExternalCallMetadata("gmail.messages.list", Funding.OwnConnection, subject, invocationId));
        var response = await client.SendAsync(request, ct);
        Assert.Single(meter.Begun);
        Assert.Single(meter.Dispatched);
        return response;
    }

    private sealed class DummyPriceList : IPriceList
    {
        public long? MicrosPerUnit(CostKind kind, string item) => null;
    }

    private sealed class FakeContextAccessor(string traceId) : IExternalCallContextAccessor
    {
        public string RequireTraceId() => traceId;
    }

    private sealed class StubTransport(HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(status) { RequestMessage = request });
    }

    private sealed class FakeCostMeter : ICostMeter
    {
        private int _seq;
        public List<ExternalCallRequest> Begun { get; } = [];
        public List<ExternalCallHandle> Dispatched { get; } = [];
        public List<(ExternalCallHandle Handle, ExternalCallOutcome Outcome)> Completed { get; } = [];

        public void Reset()
        {
            Begun.Clear();
            Dispatched.Clear();
            Completed.Clear();
        }

        public ValueTask<Cost> RecordAsync(CostKind kind, string item, decimal quantity, string unit, Funding funding,
            string costId, CancellationToken cancellationToken, CostSubject? subject = null)
            => throw new NotSupportedException();

        public ValueTask<ExternalCallHandle> BeginExternalCallAsync(ExternalCallRequest request, CancellationToken cancellationToken)
        {
            Begun.Add(request);
            return ValueTask.FromResult(new ExternalCallHandle($"handle-{++_seq}"));
        }

        public ValueTask MarkExternalCallDispatchStartedAsync(ExternalCallHandle handle, CancellationToken cancellationToken)
        {
            Dispatched.Add(handle);
            return ValueTask.CompletedTask;
        }

        public ValueTask<ExternalCallCompletion> CompleteExternalCallAsync(
            ExternalCallHandle handle, ExternalCallOutcome outcome, CancellationToken cancellationToken)
        {
            Completed.Add((handle, outcome));
            return ValueTask.FromResult(new ExternalCallCompletion(handle, ExternalAccountingStatus.Settled));
        }
    }
}
