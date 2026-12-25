using IntoChat.Access;
using IntoChat.Capabilities.Identity;
using IntoChat.Host.Kernel;
using IntoChat.Kernel;
using IntoChat.Modules.Apps;
using IntoChat.Neurons;
using Orleans;

namespace IntoChat.Marketplace;

internal sealed class AppRuntimePorts(
    IGrainFactory? grainFactory = null,
    IMarketplace? marketplace = null,
    IHostedAppTypes? hostedAppTypes = null,
    CallerAuthority? callerAuthority = null,
    ISandboxRuntimeBridge? sandboxBridge = null,
    IBehaviorScriptCompiler? scriptCompiler = null,
    IKernel? kernel = null,
    IIdentityClient? identityClient = null,
    IIdentity? identity = null,
    INeuronProxies? neuronProxies = null,
    IBrainObserver? brainObserver = null)
{
    public IGrainFactory? GrainFactory => grainFactory;
    public IMarketplace? Marketplace => marketplace;
    public IHostedAppTypes? HostedAppTypes => hostedAppTypes;
    public CallerAuthority? CallerAuthority => callerAuthority;
    public ISandboxRuntimeBridge? SandboxBridge => sandboxBridge;
    public IBehaviorScriptCompiler? ScriptCompiler => scriptCompiler;
    public IKernel? Kernel => kernel;
    public IIdentityClient? IdentityClient => identityClient;
    public IIdentity? Identity => identity;
    public INeuronProxies? NeuronProxies => neuronProxies;
    public IBrainObserver? BrainObserver => brainObserver;
}
