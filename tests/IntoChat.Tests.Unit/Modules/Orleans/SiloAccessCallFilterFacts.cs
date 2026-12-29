using System.Reflection;
using IntoChat.Neurons;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Software.Chat.Contracts;
using Microsoft.Software.Orleans.Filters;
using Orleans;
using Orleans.Runtime;
using Orleans.Serialization.Invocation;

namespace IntoChat.Tests.Unit.Modules.Orleans;

public sealed class SiloAccessCallFilterFacts
{
    [Fact]
    public async Task AllowsOrleansTimerInvokerAndStampsKernelCallerScope()
    {
        var timerInvokerType = typeof(Silo).Assembly.GetTypes()
            .FirstOrDefault(static t => string.Equals(t.Name, "IGrainTimerInvoker", StringComparison.Ordinal));
        Assert.NotNull(timerInvokerType);
        var invokeMethod = timerInvokerType!.GetMethod("InvokeCallbackAsync", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(invokeMethod);

        var carrier = new TestCallerCarrier();
        var filter = new SiloAccessCallFilter(carrier, carrier);
        var targetId = GrainId.Create("app.ino", "owner/app.ino/default");

        Caller? observedCaller = null;
        var observedKernelScope = false;
        var ctx = new FakeIncomingGrainCallContext(targetId, invokeMethod!, () =>
        {
            observedCaller = carrier.Current;
            observedKernelScope = carrier.KernelScopeActive;
            return Task.CompletedTask;
        });

        await filter.Invoke(ctx);

        Assert.True(ctx.Invoked);
        Assert.True(observedKernelScope);
        Assert.NotNull(observedCaller);
        Assert.IsType<Actor.Kernel>(observedCaller!.Actor);
        Assert.Equal("owner", observedCaller.Brain.Value);
        Assert.Equal("owner/app.ino/default", observedCaller.Via?.ToString());
        Assert.Null(carrier.Current);
        Assert.False(carrier.KernelScopeActive);
    }

    [Fact]
    public async Task RejectsUnstampedDomainGrainCall()
    {
        var carrier = new TestCallerCarrier();
        var filter = new SiloAccessCallFilter(carrier, carrier);
        var targetId = GrainId.Create("chat.conversation", "owner/chat.conversation/main");
        var method = typeof(IConversation).GetMethod(nameof(IConversation.ReadPageAsync))!;
        var ctx = new FakeIncomingGrainCallContext(targetId, method, static () => Task.CompletedTask);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => filter.Invoke(ctx));
        Assert.False(ctx.Invoked);
    }

    private sealed class TestCallerCarrier : ICallerAmbient, ICallerCarrier
    {
        public Caller? Current { get; private set; }
        public bool KernelScopeActive { get; private set; }
        public bool IsKernelActive => KernelScopeActive;

        public IDisposable Enter(Caller? caller)
        {
            var prev = Current;
            Current = caller;
            return new Scope(() => Current = prev);
        }

        public IDisposable EnterKernelScope(bool clearCaller = true)
        {
            var prevScope = KernelScopeActive;
            var prevCaller = Current;
            KernelScopeActive = true;
            if (clearCaller) { Current = null; }
            return new Scope(() =>
            {
                KernelScopeActive = prevScope;
                if (clearCaller) { Current = prevCaller; }
            });
        }

        public IDisposable EnterEdgeScope() => new Scope(static () => { });

        private sealed class Scope(Action onDispose) : IDisposable
        {
            public void Dispose() => onDispose();
        }
    }

    private sealed class FakeIncomingGrainCallContext(GrainId targetId, MethodInfo interfaceMethod, Func<Task> onInvoke)
        : IIncomingGrainCallContext
    {
        public bool Invoked { get; private set; }
        public object Grain => this;
        public IAddressable? Target => null;
        public GrainId? SourceId => null;
        public GrainId TargetId => targetId;
        public GrainInterfaceType InterfaceType => default;
        public string InterfaceName => interfaceMethod.DeclaringType?.Name ?? string.Empty;
        public string MethodName => interfaceMethod.Name;
        public IInvokable Request => throw new NotSupportedException();
        public IGrainContext TargetContext => throw new NotSupportedException();
        public MethodInfo ImplementationMethod => interfaceMethod;
        public MethodInfo InterfaceMethod => interfaceMethod;
        public object? Result { get; set; }
        public Response? Response { get; set; }

        public Task Invoke()
        {
            Invoked = true;
            return onInvoke();
        }
    }
}
