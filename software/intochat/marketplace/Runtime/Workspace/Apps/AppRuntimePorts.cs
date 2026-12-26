using IntoChat.Access;
using IntoChat.Software.Marketplace.Contracts.Marketplace;
using IntoChat.Software.Marketplace.Contracts.Skills;
using IntoChat.Software.Marketplace.Runtime.Workspace;
using IntoChat.Software.Marketplace.Runtime.Workspace.Apps;
using IntoChat.Software.Marketplace.Runtime.Workspace.Brain;
using IntoChat.Software.Marketplace.Runtime.Workspace.Endpoints;
using IntoChat.Software.Marketplace.Runtime.Workspace.Features;
using IntoChat.Software.Marketplace.Runtime.Workspace.Friends;
using IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;
using IntoChat.Software.Marketplace.Runtime.Workspace.Sharing;
using IntoChat.Software.Marketplace.Runtime.Workspace.Shell;
using IntoChat.Software.Marketplace.Runtime.Workspace.System;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Host.Kernel;
using IntoChat.Sdk.Orleans.Runtime;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Kernel;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.AI.Ino;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools.Diagnostics;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Host;
using IntoChat.Neurons;
using Orleans;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Apps;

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
