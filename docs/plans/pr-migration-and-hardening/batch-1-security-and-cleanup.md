# Batch 1 — Security Hardening & Code Health Cleanup

> **PRs Migrated:** `#1097`, `#1081`, `#1078`, `#1089`, `#1079`, `#1076`, `#1077` *(7 PRs)*
> **Target Branch:** `feat/pgrust-default-and-dynamic-ports`
> **Commit Message:** `fix(security,os,mesh,marketplace): fail-closed loopback/CIDR, ArtCraft auth, Mesh & Ed25519 trust, dead-code cleanup`

---

## 1. Grill Findings & Mandatory Fixes Over Raw PRs

1. **`#1076` (`CapabilityGrantVerifier`) — Preserve `E:\intochat\cloud` Compatibility:**
   - `E:\intochat\cloud` (`MeshCloudModule.cs`) calls `new CapabilityGrantVerifier(clock: sp.GetService<TimeProvider>() ?? TimeProvider.System)`.
   - **Fix:** Keep `(TimeProvider? clock = null, ICapabilityGrantTrustPolicy? trustPolicy = null)` defaulting `trustPolicy ?? DenyAllCapabilityGrantTrustPolicy.Instance` (fail-closed!) AND add an overload `(ICapabilityGrantTrustPolicy trustPolicy, TimeProvider? clock = null)` throwing `ArgumentNullException` if null. Both `intochat` and `cloud` compile cleanly and fail closed.
2. **`#1079` (`ArtCraftWebEndpoints` + `WebAssets/host.html`) — Fix Desktop WebView2 Auth:**
   - `ui/lib/features/studios/artcraft_embed_io.dart` posts `presenceToken` via `postWebMessage` (`${studio}:auth`), and `software/artcraft/suite/Internal/WebAssets/host.html` opens `new WebSocket("/artcraft/{studio}/bridge?brain=...")`. Browser `WebSocket` cannot send custom headers (`X-IntoChat-Presence`).
   - **Fix:** Before calling `connectBridgeSocket()` in `host.html`, call `POST /identity/presence/exchange` (`credentials: "include"`, header `x-intochat-presence: hostPresenceToken`) to establish the `SameSite=Strict; HttpOnly` presence cookie accepted by `BasicCredential.VerifyPresenceProof`. Preserve our branch's `storage://` URI handling and `WebAssets/` split.
3. **`#1078` + `#1089` — Consolidate Without Regressing Null-IP Fail-Closed:**
   - Use `#1078`'s fail-closed `RuntimeShutdownEndpoints.IsLoopbackRequest` (rejects all 5 forwarding headers: `X-Forwarded-For`, `Forwarded`, `X-Real-IP`, `CF-Connecting-IP`, `X-Original-For`; validates `IUnixPeerIdentityFeature` on Linux UDS; rejects `RemoteIpAddress is null`; normalizes IPv4-mapped IPv6).
   - Combine with `#1089`'s `/0` wildcard CIDR rejection (`0.0.0.0/0`, `::/0`) in `ForwardedHeadersSetup.cs` and `MayDrain(http)` loopback guard on `POST /drain` in `RuntimeHostDefaults.cs`.
4. **`#1077` (Marketplace Ed25519 Trust Store) — CWE-347 & Grain Hygiene:**
   - Delete hardcoded deterministic private key derivation (`SHA256("intochat-first-party-skill-ed25519-publisher-v1")`).
   - Add `ISkillSignerTrustStore` / `InMemorySkillSignerTrustStore` using `CryptographicOperations.FixedTimeEquals`, AOT-safe binding under `IntoChatOS:Software:intochat:marketplace:TrustedSkillSigners`, and fail-closed `Empty` default.
   - Verify zero `.ConfigureAwait(false)` inside Orleans `MarketplaceCatalog` grain (`DB0050`). Keep `AppAuthoringService` local dev authoring working with an ephemeral per-package trust store.
5. **`#1097` & `#1081` — Zero-Trash Cleanup:**
   - Delete `NonDestructiveBrainCustodyMigrator.cs` (-123 LOC) and `LiveHttpProber.cs` (-86 LOC) (verified 0 callers in `intochat` and `cloud`).
   - Deduplicate redundant `ORLEANSEXP005` from 15 child `.csproj` files under `os/` and `sdk/` (already suppressed in root `Directory.Build.props`).

---

## 2. File Delta

- **Delete:**
  - `os/IntoChat.OS/Custody/Host/Custody/NonDestructiveBrainCustodyMigrator.cs`
  - `os/IntoChat.OS/Custody/Host/Http/LiveHttpProber.cs`
- **Add:**
  - `software/intochat/marketplace/Runtime/Workspace/Marketplace/SkillSignerTrustStore.cs`
  - `tests/IntoChat.Tests.Unit/Security/LoopbackAndForwardedHeadersFacts.cs`
  - `tests/IntoChat.Tests.Unit/Mesh/CapabilityGrantVerifierFacts.cs`
  - `software/artcraft/suite/Specs/ArtCraftWebEndpointsAuthFacts.cs`
  - `software/intochat/marketplace/Specs/SkillBundleSigningTrustFacts.cs`
- **Change:**
  - `os/IntoChat.OS/Boot/RuntimeShutdownEndpoints.cs`
  - `os/IntoChat.OS/Boot/RuntimeHostDefaults.cs`
  - `os/IntoChat.OS/Custody/Host/Http/Surface/ForwardedHeadersSetup.cs`
  - `software/artcraft/suite/Internal/ArtCraftWebEndpoints.cs`
  - `software/artcraft/suite/Internal/WebAssets/host.html`
  - `sdk/IntoChat.Sdk.Identity/Mesh/CapabilityGrantVerifier.cs`
  - `os/IntoChat.OS/Custody/Host/Mesh/FileSystemMeshShardStore.cs`
  - `os/IntoChat.OS/Custody/Host/Mesh/MeshHttpEndpoints.cs`
  - `software/intochat/mesh/MeshSoftware.cs`
  - `software/intochat/mesh/Specs/IrohNatTraversalAndRelayFallbackSteps.cs`
  - `tests/IntoChat.Tests.Unit/Mesh/Wave8PersonalAeadAndMeshSyncFacts.cs`
  - `software/intochat/marketplace/Runtime/Shell/Skills/{ShippedSkillCatalog,SkillSigningAndWeightCodec}.cs`
  - `software/intochat/marketplace/Runtime/Workspace/Agents/AppAuthoringService.cs`
  - `software/intochat/marketplace/Runtime/Workspace/Marketplace/{BundlePrivacyAndSafetyScanner,MarketplaceCatalog,MarketplaceSkillEndpoints,MeshSkillEndpoints,SkillBundleHttpValidator,SkillBundleSigning,SkillCliBootstrap,SkillCliVerification}.cs`
  - `software/intochat/marketplace/Software.cs`
  - 15 child `.csproj` files under `os/` and `sdk/` (`ORLEANSEXP005` dedup)

---

## 3. Core `Old Code -> New Code`

```csharp
// sdk/IntoChat.Sdk.Identity/Mesh/CapabilityGrantVerifier.cs
public sealed class CapabilityGrantVerifier(TimeProvider? clock = null, ICapabilityGrantTrustPolicy? trustPolicy = null)
{
    public static readonly TimeSpan MaxClockSkew = TimeSpan.FromMinutes(5);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ICapabilityGrantTrustPolicy _trustPolicy = trustPolicy ?? DenyAllCapabilityGrantTrustPolicy.Instance;

    public CapabilityGrantVerifier(ICapabilityGrantTrustPolicy trustPolicy, TimeProvider? clock = null)
        : this(clock, trustPolicy ?? throw new ArgumentNullException(nameof(trustPolicy))) { }
}
```

```javascript
// software/artcraft/suite/Internal/WebAssets/host.html
async function establishPresenceCookieAndConnectBridge() {
  if (hostPresenceToken) {
    await fetch("/identity/presence/exchange", {
      method: "POST",
      credentials: "include",
      headers: { "x-intochat-presence": hostPresenceToken }
    }).catch(() => {});
  }
  connectBridgeSocket();
}
```

---

## 4. Verification Gate (Mandatory Before Commit)

```powershell
dotnet build IntoChat.slnx -c Release -p:UseSharedCompilation=false
dotnet test --project tests/IntoChat.Architecture.Tests.Unit/IntoChat.Architecture.Tests.Unit.csproj -c Release --no-build
dotnet test --project tests/IntoChat.Tests.Unit/IntoChat.Tests.Unit.csproj -c Release --no-build -- --filter-class "*LoopbackAndForwardedHeaders*" --filter-class "*CapabilityGrantVerifier*" --filter-class "*Wave8PersonalAead*"
dotnet test --project software/artcraft/suite/ArtCraft.Software.Suite.csproj -c Release --no-build -- --filter-class "*ArtCraftWebEndpointsAuth*"
dotnet test --project software/intochat/marketplace/IntoChat.Software.Marketplace.csproj -c Release --no-build -- --filter-class "*SkillBundleSigningTrust*"
dotnet build E:\intochat\cloud\IntoChat.Cloud.slnx -c Release
dotnet test --project E:\intochat\cloud\tests\IntoChat.Cloud.Tests.Unit\IntoChat.Cloud.Tests.Unit.csproj -c Release --no-build
```
