# IntoChat.OS.Kernel

The operating system: the named module composition, the OS apps, in-process MCP, and the host that runs them.

Module id: `orleans`.

How to test: this module has no tests project yet.

Documentation: `docs/modules.md` at the repository root.

<!-- BEGIN GENERATED options -->
Configuration section: `IntoChatOS:Modules:orleans:Options` (environment prefix `IntoChatOS__Modules__orleans__Options__`).

Options:

None.

Secrets (names only; values are sealed per brain, never configuration):

None.

Contracts: assembly `IntoChat.OS.Host` (`IAuthenticatedTimeProbe`, `IBootstrapStrategy`, `IClusterMembershipFeed`, `ICluster`, `IConfinedProcessRunner`, `ICustodyStrategy`, `IDaemonProcessHandle`, `IDaemonProcessLauncher`, `IFido2HmacSecretProvider`, `IHardwareProbe`, `IHostedAppTypes`, `IIsolationStrategy`, `IKernel`, `ILedgerAnchorStrategy`, `ILicenseCheck`, `IModuleTypeSource`, `IMountSyscall`, `INftablesLoader`, `IOsModule`, `IPid1SystemCalls`, `IProcessRunner`, `IStrongBoxKeymintTransport`, `ISyncMeshStrategy`, `ISystemClockSetter`, `ITpm2Transport`, `IUnixPeerIdentityFeature`, `IVoiceTransportStrategy`, `IWatchdogDevice`, `IWireGuardBackend`).
Hosting: runs in process.
<!-- END GENERATED -->
