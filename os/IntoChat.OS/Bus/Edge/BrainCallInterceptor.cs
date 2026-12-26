using Grpc.Core;
using Grpc.Core.Interceptors;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;

namespace IntoChat.Kernel.Platform
{
    internal interface IBrainScopedRequest
    {
        string BrainId { get; }
    }

    internal sealed class BrainCallInterceptor(
        CallerAuthority authority,
        ILogger<BrainCallInterceptor> logger) : Interceptor
    {
        public override async Task<TResponse> UnaryServerHandler<TRequest, TResponse>(
            TRequest request,
            ServerCallContext context,
            UnaryServerMethod<TRequest, TResponse> continuation)
        {
            try
            {
                using var entered = await EnterAsync(request, context);
                return await continuation(request, context);
            }
            catch (Exception error) when (error is not RpcException and not OperationCanceledException)
            {
                throw BrainCall.Translate(error, logger);
            }
        }

        public override async Task ServerStreamingServerHandler<TRequest, TResponse>(
            TRequest request,
            IServerStreamWriter<TResponse> responseStream,
            ServerCallContext context,
            ServerStreamingServerMethod<TRequest, TResponse> continuation)
        {
            try
            {
                using var entered = await EnterAsync(request, context);
                await continuation(request, responseStream, context);
            }
            catch (Exception error) when (error is not RpcException and not OperationCanceledException)
            {
                throw BrainCall.Translate(error, logger);
            }
        }

        private async Task<IDisposable> EnterAsync<TRequest>(TRequest request, ServerCallContext context)
        {
            if (request is not IBrainScopedRequest scoped)
            {
                throw new RpcException(new Status(StatusCode.InvalidArgument, "brain_id is required."));
            }

            var caller = await BrainCall.Enter(context, scoped.BrainId);
            return authority.Enter(caller);
        }
    }
}

namespace IntoChat.Kernel.Platform.Proto
{
    public sealed partial class CallRequest : IBrainScopedRequest;
    public sealed partial class NeuronStateRequest : IBrainScopedRequest;
    public sealed partial class WatchRequest : IBrainScopedRequest;
    public sealed partial class FollowRequest : IBrainScopedRequest;
    public sealed partial class BrainScopeRequest : IBrainScopedRequest;
    public sealed partial class ConnectSynapseRequest : IBrainScopedRequest;
    public sealed partial class DisconnectSynapseRequest : IBrainScopedRequest;
    public sealed partial class SendSignalRequest : IBrainScopedRequest;
    public sealed partial class AskSignalRequest : IBrainScopedRequest;
    public sealed partial class LearnOutcomeRequest : IBrainScopedRequest;
}
