# Batch 1 — Security Hardening & Code Health Cleanup

> **Execution Mode:** `EXECUTE` *(when run by `/goal`; already grilled and approved)*
> **PRs Migrated Manually (Never Merge Directly):** `#1097`, `#1081`, `#1078`, `#1089`, `#1079`, `#1076`, `#1077` *(7 PRs)*
> **Target Branch:** `feat/pgrust-default-and-dynamic-ports`
> **Commit Message:** `fix(security,os,mesh,marketplace): fail-closed loopback/CIDR, ArtCraft auth, Mesh & Ed25519 trust, dead-code cleanup`
> **Out of Scope:** Do not alter `IntoChat.Sdk.Wire`, existing `IntoChatOS:Software:*` config keys, frozen `framework/src/DigitalBrain`, or `E:\intochat\cloud` source files (`E:\intochat\cloud` must remain 100% binary/source compatible and pass its unit tests untouched).

---

## 1. Framework, Tech & Cross-Repo Grill Findings (Mandatory Fixes Over Raw PRs)

1. **`#1076` (`CapabilityGrantVerifier` + `FileSystemMeshShardStore` + `MeshHttpEndpoints`) — Preserve `E:\intochat\cloud` Compatibility:**
   - Cross-repo audit verified `MeshCloudModule.cs:43` in `E:\intochat\cloud` (`IntoChat.Cloud` Mesh module) calls `new CapabilityGrantVerifier(clock: sp.GetService<TimeProvider>() ?? TimeProvider.System)` and `CloudMeshShardStoreFacts.cs` resolves it.
   - Raw `#1076` broke Cloud by swapping the constructor parameter order to `(ICapabilityGrantTrustPolicy trustPolicy, TimeProvider? clock = null)`.
   - **Mandatory Fix:**
     - Keep primary constructor `(TimeProvider? clock = null, ICapabilityGrantTrustPolicy? trustPolicy = null)` defaulting `_trustPolicy = trustPolicy ?? DenyAllCapabilityGrantTrustPolicy.Instance` (fail-closed) AND add an overload `(ICapabilityGrantTrustPolicy trustPolicy, TimeProvider? clock = null)` throwing `ArgumentNullException` if `trustPolicy` is `null`.
     - Add `DenyAllCapabilityGrantTrustPolicy.Instance` (`IsTrustedGrantIssuer => false`, `GetMinimumRevocationEpoch => 0`) and `AllowListedCapabilityGrantTrustPolicy` (constant-time `CryptographicOperations.FixedTimeEquals` on issuer SPKI + per-issuer minimum revocation epoch).
     - Add `CapabilityGrantFailure.NotYetValid` and `public static readonly TimeSpan MaxClockSkew = TimeSpan.FromMinutes(5);`.
     - Reject `grant.ExpiresAtUtc <= grant.IssuedAtUtc` (`MalformedGrant`), reject `grant.IssuedAtUtc > now + MaxClockSkew` (`NotYetValid`), reject `now >= grant.ExpiresAtUtc` (`Expired`), and enforce `_trustPolicy.IsTrustedGrantIssuer` unconditionally (never `if (trustPolicy is not null)`).
     - In `os/IntoChat.OS/Custody/Host/Mesh/FileSystemMeshShardStore.cs` (`PutManifestAsync`), verify `ZeroKnowledgeShardSealer.VerifyManifest(manifest)` before persisting AND pin `existing.OwnerPublicKeySpki` using `CryptographicOperations.FixedTimeEquals` (throw `CryptographicException` on invalid signature or owner key mismatch to prevent manifest takeover).
     - In `os/IntoChat.OS/Custody/Host/Mesh/MeshHttpEndpoints.cs`, catch `CryptographicException` on manifest upload and map to HTTP `403 Forbidden` (no exception stack leak).
     - Update `software/intochat/mesh/MeshSoftware.cs`, `software/intochat/mesh/Specs/IrohNatTraversalAndRelayFallbackSteps.cs`, and `tests/IntoChat.Tests.Unit/Mesh/Wave8PersonalAeadAndMeshSyncFacts.cs` to pass explicit trust policies.

2. **`#1079` (`ArtCraftWebEndpoints.cs` + `WebAssets/host.html`) — Fix Desktop WebView2 401 Cookie Race & Preserve Branch Refactors:**
   - Current branch extracted `host.html` to `software/artcraft/suite/Internal/WebAssets/host.html` and added `storage://` URI handling in `ArtCraftWebEndpoints.cs` — preserve BOTH.
   - Current `ArtCraftWebEndpoints.cs:66-70` allows unauthenticated `/artcraft/{studioId}/bridge` whenever `remoteIp is null || IPAddress.IsLoopback(remoteIp)` (`.AllowAnonymous()`), and `GET/PUT /api/artcraft/leased-file`, `POST /api/artcraft/lease-folder`, and `/brains/{brainId}/workspace-files/{**relPath}` lack strict policy/brain authorization.
   - Current `WebAssets/host.html:381` calls `connectBridgeSocket()` immediately upon `${studio}:ready` BEFORE Flutter sends `${studio}:auth` (`hostPresenceToken`), and never exchanges `hostPresenceToken` for a session cookie. Browser `WebSocket` API cannot attach custom `X-IntoChat-Presence` headers.
   - **Mandatory Fix (Server):**
     - Gate `/artcraft/{studioId}/bridge`, `GET/PUT /api/artcraft/leased-file`, and `POST /api/artcraft/lease-folder` with `.RequireAuthorization("IntoChatOS.Policy")` + `AuthorizeBrainAsync(ctx, brainId)` (verify authenticated caller matches target `brainId` or kernel/owner policy).
     - Move `/brains/{brainId}/workspace-files/{**relPath}` onto `BrainRouteGroups.Brain` (inherits policy + brain authorization).
     - Keep static bundle assets (`/artcraft/intochat-fs-shim.js`, `/artcraft/{studioId}`, `/artcraft/{studioId}/host.html`, `/artcraft/{studioId}/{**asset}`) `.AllowAnonymous()` with strict `COOP`/`COEP`/`CORP`/`nosniff` headers.
   - **Mandatory Fix (Client `WebAssets/host.html`):**
     - Track `studioReady` and `bridgeAuthReady` state.
     - Under `hasWebView2`, defer `connectBridgeSocket()` until `${studio}:auth` delivers `hostPresenceToken`, call `POST /identity/presence/exchange` (`credentials: "include"`, header `x-intochat-presence: hostPresenceToken`) to mint the `HttpOnly; SameSite=Strict` presence cookie accepted by `BasicCredential.VerifyPresenceProof`, and ONLY THEN open `/artcraft/{studio}/bridge`.
     - When `!hasWebView2` (regular browser session with existing cookie), connect directly on `${studio}:ready`.

3. **`#1078` + `#1089` (Loopback Fail-Closed, `/0` CIDR Guard & `/drain` Guard) — Consolidate Without Regressing Null-IP:**
   - `#1089` had a fail-open defect (`remoteIp is null => true`) and omitted `X-Real-IP` and Linux UDS peer verification.
   - **Mandatory Fix:**
     - `os/IntoChat.OS/Boot/RuntimeShutdownEndpoints.cs`: `IsLoopbackRequest(HttpContext http)` MUST be fail-closed:
       1. Reject if ANY of the 5 proxy forwarding headers is present: `X-Forwarded-For`, `Forwarded`, `X-Real-IP`, `CF-Connecting-IP`, `X-Original-For`.
       2. On Linux/Unix Domain Socket (`remoteIp is null`), allow ONLY if `http.Features.Get<IUnixPeerIdentityFeature>()` is present and matches current process UID (`peer.Uid == currentUid`); otherwise return `false` (never `remoteIp is null => true`).
       3. Normalize IPv4-mapped IPv6 (`remoteIp.IsIPv4MappedToIPv6 ? remoteIp.MapToIPv4() : remoteIp`) before checking `IPAddress.IsLoopback(normalized)`.
     - `os/IntoChat.OS/Custody/Host/Http/Surface/ForwardedHeadersSetup.cs`: Reject `/0` wildcard CIDRs (`0.0.0.0/0`, `::/0`) by checking `if (network.PrefixLength == 0)` and throwing `InvalidOperationException` in `AddKnownProxiesAndNetworks`.
     - `os/IntoChat.OS/Boot/RuntimeHostDefaults.cs`: Gate `POST /drain` with `MayDrain(http)` (requires `RuntimeShutdownEndpoints.IsLoopbackRequest(http)` + valid presence proof or kernel auth, returning 403/401 when violated).

4. **`#1077` (Marketplace Ed25519 Trust Store — CWE-347) — Delete Hardcoded Private Key & Enforce Explicit Signer Trust:**
   - Delete the hardcoded deterministic private key derivation (`SHA256("intochat-first-party-skill-ed25519-publisher-v1")`) from `ShippedSkillCatalog.cs` / `SkillSigningAndWeightCodec.cs`.
   - Add `software/intochat/marketplace/Runtime/Workspace/Marketplace/SkillSignerTrustStore.cs` defining `ISkillSignerTrustStore` + `InMemorySkillSignerTrustStore` (immutable, `Empty` fail-closed default, constant-time `CryptographicOperations.FixedTimeEquals` on 32-byte Ed25519 public keys, enforces `Manifest.Publisher` matches `SkillId` publisher prefix before trusting a publisher key).
   - Bind trusted signers via AOT-safe configuration grammar `IntoChatOS:Software:intochat:marketplace:TrustedSkillSigners` (dictionary `publisher -> hex public key(s)`). Verified zero pre-signed `*.skillbundle.json` seed files exist in the repo, so `Empty` default will not break cold boot.
   - Update `SkillBundleSigning.VerifyBundleSignature(SoftwareSkillPackage bundle, ISkillSignerTrustStore trustStore, out string? error)` to require a trusted signer from `trustStore` (rejecting self-signed bundles when `trustStore` is empty or does not trust `(publisher, pubBytes)`).
   - Keep `AppAuthoringService.cs` local dev authoring working by constructing an ephemeral single-publisher `InMemorySkillSignerTrustStore` for the author's session keypair.
   - Audit `MarketplaceCatalog.cs` (Orleans grain) to guarantee ZERO `.ConfigureAwait(false)` (`DB0050`) and proper `ISkillSignerTrustStore` DI injection.

5. **`#1097` & `#1081` (Zero-Trash Dead Code & `ORLEANSEXP005` Cleanup + Permanent Ratchet):**
   - Verified 0 callers in both `e:\intochat\intochat` and `E:\intochat\cloud` for `NonDestructiveBrainCustodyMigrator.cs` (-123 LOC) and `LiveHttpProber.cs` (-86 LOC) — delete both.
   - Verified `Directory.Build.props` and `os/IntoChat.Kernel/IntoChat.Kernel.csproj` already dropped `ORLEANSEXP005`, while **14** child `.csproj` files still redundantly list `ORLEANSEXP005` in `<NoWarn>` — remove `ORLEANSEXP005;` from all 14 exact files listed below. (Duplicate `IntoChat.Generators.csproj` analyzer refs in `Microsoft.Software.Orleans.csproj` & `IntoChat.Kernel.csproj` were already removed and ratcheted in `AutoUpdateAndHygieneRatchetFacts`.)
   - Add a permanent architecture ratchet in `tests/IntoChat.Architecture.Tests.Unit/AutoUpdateAndHygieneRatchetFacts.cs` asserting ZERO `.csproj` / `.props` files contain `ORLEANSEXP005`, and asserting neither `NonDestructiveBrainCustodyMigrator` nor the hardcoded Ed25519 seed string exists anywhere in source.

---

## 2. Exact File Delta

### Delete (2 files, -209 LOC)
- `os/IntoChat.OS/Custody/Host/Custody/NonDestructiveBrainCustodyMigrator.cs`
- `os/IntoChat.OS/Custody/Host/Http/LiveHttpProber.cs`

### Add (5 files)
- `software/intochat/marketplace/Runtime/Workspace/Marketplace/SkillSignerTrustStore.cs`
- `tests/IntoChat.Tests.Unit/Security/LoopbackAndForwardedHeadersFacts.cs`
- `tests/IntoChat.Tests.Unit/Mesh/CapabilityGrantVerifierFacts.cs`
- `software/artcraft/suite/Specs/ArtCraftWebEndpointsAuthFacts.cs`
- `software/intochat/marketplace/Specs/SkillBundleSigningTrustFacts.cs`

### Change (36 files)
- **Loopback, CIDR & `/drain` (`#1078` + `#1089`):**
  - `os/IntoChat.OS/Boot/RuntimeShutdownEndpoints.cs`
  - `os/IntoChat.OS/Boot/RuntimeHostDefaults.cs`
  - `os/IntoChat.OS/Custody/Host/Http/Surface/ForwardedHeadersSetup.cs`
- **ArtCraft Auth & WebView2 Cookie Exchange (`#1079`):**
  - `software/artcraft/suite/Internal/ArtCraftWebEndpoints.cs`
  - `software/artcraft/suite/Internal/WebAssets/host.html`
- **Mesh Grant Trust & Manifest Pinning (`#1076`):**
  - `sdk/IntoChat.Sdk.Identity/Mesh/CapabilityGrantVerifier.cs`
  - `os/IntoChat.OS/Custody/Host/Mesh/FileSystemMeshShardStore.cs`
  - `os/IntoChat.OS/Custody/Host/Mesh/MeshHttpEndpoints.cs`
  - `software/intochat/mesh/MeshSoftware.cs`
  - `software/intochat/mesh/Specs/IrohNatTraversalAndRelayFallbackSteps.cs`
  - `tests/IntoChat.Tests.Unit/Mesh/Wave8PersonalAeadAndMeshSyncFacts.cs`
- **Marketplace Ed25519 Trust Store (`#1077`):**
  - `software/intochat/marketplace/Runtime/Shell/Skills/ShippedSkillCatalog.cs`
  - `software/intochat/marketplace/Runtime/Shell/Skills/SkillSigningAndWeightCodec.cs`
  - `software/intochat/marketplace/Runtime/Workspace/Agents/AppAuthoringService.cs`
  - `software/intochat/marketplace/Runtime/Workspace/Marketplace/BundlePrivacyAndSafetyScanner.cs`
  - `software/intochat/marketplace/Runtime/Workspace/Marketplace/MarketplaceCatalog.cs`
  - `software/intochat/marketplace/Runtime/Workspace/Marketplace/MarketplaceSkillEndpoints.cs`
  - `software/intochat/marketplace/Runtime/Workspace/Marketplace/MeshSkillEndpoints.cs`
  - `software/intochat/marketplace/Runtime/Workspace/Marketplace/SkillBundleHttpValidator.cs`
  - `software/intochat/marketplace/Runtime/Workspace/Marketplace/SkillBundleSigning.cs`
  - `software/intochat/marketplace/Runtime/Workspace/Marketplace/SkillCliBootstrap.cs`
  - `software/intochat/marketplace/Runtime/Workspace/Marketplace/SkillCliVerification.cs`
  - `software/intochat/marketplace/Software.cs`
- **Ratchet & `ORLEANSEXP005` Cleanup (`#1081` + `#1097`):**
  - `tests/IntoChat.Architecture.Tests.Unit/AutoUpdateAndHygieneRatchetFacts.cs`
  - `os/IntoChat.OS/IntoChat.OS.csproj`
  - `sdk/IntoChat/IntoChat.csproj`
  - `sdk/IntoChat.Sdk.AI/IntoChat.Sdk.AI.csproj`
  - `sdk/IntoChat.Sdk.Cloud/IntoChat.Sdk.Cloud.csproj`
  - `sdk/IntoChat.Sdk.Connectors/IntoChat.Sdk.Connectors.csproj`
  - `sdk/IntoChat.Sdk.Data/IntoChat.Sdk.Data.csproj`
  - `sdk/IntoChat.Sdk.Identity/IntoChat.Sdk.Identity.csproj`
  - `sdk/IntoChat.Sdk.Memory/IntoChat.Sdk.Memory.csproj`
  - `sdk/IntoChat.Sdk.Orleans/IntoChat.Sdk.Orleans.csproj`
  - `sdk/IntoChat.Sdk.Sandbox/IntoChat.Sdk.Sandbox.csproj`
  - `sdk/IntoChat.Sdk.Secrets/IntoChat.Sdk.Secrets.csproj`
  - `sdk/IntoChat.Sdk.Settings/IntoChat.Sdk.Settings.csproj`
  - `sdk/IntoChat.Sdk.Storage/IntoChat.Sdk.Storage.csproj`
  - `sdk/IntoChat.Sdk.Tools/IntoChat.Sdk.Tools.csproj`

---

## 3. Core `Old Code -> New Code`

### 3.1 Loopback Fail-Closed, `/0` CIDR Guard & `/drain` (`#1078` + `#1089`)

```csharp
// os/IntoChat.OS/Boot/RuntimeShutdownEndpoints.cs
// OLD:
public static bool IsLoopbackRequest(HttpContext http)
{
    ArgumentNullException.ThrowIfNull(http);
    var remoteIp = http.Connection.RemoteIpAddress;
    return remoteIp is null || IPAddress.IsLoopback(remoteIp);
}

// NEW:
private static readonly string[] ForwardingHeaders =
[
    "X-Forwarded-For",
    "Forwarded",
    "X-Real-IP",
    "CF-Connecting-IP",
    "X-Original-For",
];

public static bool IsLoopbackRequest(HttpContext http)
{
    ArgumentNullException.ThrowIfNull(http);
    foreach (var header in ForwardingHeaders)
    {
        if (http.Request.Headers.ContainsKey(header))
        {
            return false;
        }
    }

    var remoteIp = http.Connection.RemoteIpAddress;
    if (remoteIp is null)
    {
        // Fail-closed unless Linux/Unix Domain Socket peer matches current UID.
        return http.Features.Get<IUnixPeerIdentityFeature>() is { IsUnixDomainSocket: true, Peer: { } peer }
            && UnixSocketPeerCredentials.CurrentProcessUserId() is { } currentUid
            && peer.UserId == currentUid;
    }

    var normalized = remoteIp.IsIPv4MappedToIPv6 ? remoteIp.MapToIPv4() : remoteIp;
    return IPAddress.IsLoopback(normalized);
}
```

```csharp
// os/IntoChat.OS/Custody/Host/Http/Surface/ForwardedHeadersSetup.cs
// NEW inside AddKnownProxiesAndNetworks:
foreach (var item in configuration.GetSection(resolvedSection + ":KnownProxies").GetChildren())
{
    if (!IPAddress.TryParse(item.Value, out var address))
    {
        throw new InvalidOperationException($"Invalid {resolvedSection}:KnownProxies entry.");
    }
    if (address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any))
    {
        throw new InvalidOperationException($"{resolvedSection}:KnownProxies must not contain a wildcard unspecified address.");
    }
    options.KnownProxies.Add(address);
}
foreach (var item in configuration.GetSection(resolvedSection + ":KnownNetworks").GetChildren())
{
    if (!System.Net.IPNetwork.TryParse(item.Value, out var network))
    {
        throw new InvalidOperationException($"Invalid {resolvedSection}:KnownNetworks entry.");
    }
    if (network.PrefixLength == 0)
    {
        throw new InvalidOperationException($"{resolvedSection}:KnownNetworks must not contain a /0 wildcard CIDR.");
    }
    options.KnownIPNetworks.Add(network);
}
```

```csharp
// os/IntoChat.OS/Boot/RuntimeHostDefaults.cs
// NEW: gate POST /drain with MayDrain(http)
private static bool MayDrain(HttpContext http)
    => RuntimeShutdownEndpoints.IsLoopbackRequest(http)
        && RuntimeShutdownEndpoints.HasValidPresenceProof(
            http.Request,
            http.RequestServices.GetService<IPresenceProof>());
```

### 3.2 ArtCraft Auth & WebView2 Presence Cookie Exchange (`#1079`)

```csharp
// software/artcraft/suite/Internal/ArtCraftWebEndpoints.cs
// OLD: .AllowAnonymous() with `remoteIp is null || IPAddress.IsLoopback(remoteIp)`
// NEW:
app.MapGet("/artcraft/{studioId}/bridge", async (
    string studioId,
    string? brain,
    HttpContext ctx,
    StudioBridgeHub hub) =>
{
    var desc = ArtCraftCatalog.Find(studioId);
    if (desc is null || !ctx.WebSockets.IsWebSocketRequest)
    {
        ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
        return;
    }

    var brainId = new BrainId(string.IsNullOrWhiteSpace(brain) ? "owner" : brain.Trim());
    if (!await AuthorizeBrainAsync(ctx, brainId).ConfigureAwait(false))
    {
        ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }

    using var socket = await ctx.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
    await hub.AcceptWebSocketAsync(brainId, desc.Id, socket, ctx.RequestAborted).ConfigureAwait(false);
}).RequireAuthorization("IntoChatOS.Policy");
// Also gate GET/PUT /api/artcraft/leased-file and POST /api/artcraft/lease-folder with
// .RequireAuthorization("IntoChatOS.Policy") + AuthorizeBrainAsync(ctx, brainId),
// and map /brains/{brainId}/workspace-files/{**relPath} onto BrainRouteGroups.Brain.
```

```javascript
// software/artcraft/suite/Internal/WebAssets/host.html
let studioReady = false;
let bridgeAuthReady = !hasWebView2;

async function establishPresenceCookieAndConnectBridge() {
  if (hostPresenceToken) {
    await fetch("/identity/presence/exchange", {
      method: "POST",
      credentials: "include",
      headers: { "x-intochat-presence": hostPresenceToken }
    }).catch(() => {});
  }
  bridgeAuthReady = true;
  if (studioReady) {
    connectBridgeSocket();
  }
}

// In handleFromHost when msg.type === studio + ":auth":
//   hostPresenceToken = msg.presenceToken || "";
//   void establishPresenceCookieAndConnectBridge();
// In window message listener when data.type === studio + ":ready":
//   studioReady = true;
//   if (bridgeAuthReady) { connectBridgeSocket(); }
```

### 3.3 Mesh CapabilityGrantVerifier & Manifest Pinning (`#1076`)

```csharp
// sdk/IntoChat.Sdk.Identity/Mesh/CapabilityGrantVerifier.cs
public sealed class DenyAllCapabilityGrantTrustPolicy : ICapabilityGrantTrustPolicy
{
    public static DenyAllCapabilityGrantTrustPolicy Instance { get; } = new();
    public bool IsTrustedGrantIssuer(string issuerBrainId, ReadOnlyMemory<byte> spki) => false;
    public long GetMinimumRevocationEpoch(string issuerBrainId) => 0;
}

public sealed class CapabilityGrantVerifier(
    TimeProvider? clock = null,
    ICapabilityGrantTrustPolicy? trustPolicy = null)
{
    public static readonly TimeSpan MaxClockSkew = TimeSpan.FromMinutes(5);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ICapabilityGrantTrustPolicy _trustPolicy = trustPolicy ?? DenyAllCapabilityGrantTrustPolicy.Instance;

    public CapabilityGrantVerifier(ICapabilityGrantTrustPolicy trustPolicy, TimeProvider? clock = null)
        : this(clock, trustPolicy ?? throw new ArgumentNullException(nameof(trustPolicy))) { }
}
// Inside Verify / CheckLimitsAndQuota:
// - Reject grant.ExpiresAtUtc <= grant.IssuedAtUtc -> CapabilityGrantFailure.MalformedGrant
// - Reject !_trustPolicy.IsTrustedGrantIssuer(grant.IssuerBrainId, grant.IssuerPublicKeySpki) -> UntrustedIssuer (unconditional)
// - Reject grant.IssuedAtUtc > now + MaxClockSkew -> CapabilityGrantFailure.NotYetValid
// - Reject now >= grant.ExpiresAtUtc -> CapabilityGrantFailure.Expired
// - Reject grant.RevocationEpoch < _trustPolicy.GetMinimumRevocationEpoch(grant.IssuerBrainId) -> RevokedEpoch
```

```csharp
// os/IntoChat.OS/Custody/Host/Mesh/FileSystemMeshShardStore.cs (PutManifestAsync)
if (!ZeroKnowledgeShardSealer.VerifyManifest(manifest))
{
    throw new CryptographicException("Mesh manifest signature verification failed.");
}
if (existing is not null
    && !CryptographicOperations.FixedTimeEquals(existing.OwnerPublicKeySpki, manifest.OwnerPublicKeySpki))
{
    throw new CryptographicException("Mesh manifest owner public key mismatch.");
}
// In MeshHttpEndpoints.cs: catch (CryptographicException) => Results.StatusCode(StatusCodes.Status403Forbidden);
```

### 3.4 Marketplace Ed25519 Trust Store (`#1077`)

```csharp
// software/intochat/marketplace/Runtime/Workspace/Marketplace/SkillSignerTrustStore.cs
public interface ISkillSignerTrustStore
{
    bool IsTrustedSigner(string publisher, ReadOnlySpan<byte> publicKey32);
}

internal sealed class InMemorySkillSignerTrustStore : ISkillSignerTrustStore
{
    public static InMemorySkillSignerTrustStore Empty { get; } = new(new Dictionary<string, byte[][]>(StringComparer.OrdinalIgnoreCase));
    // Constant-time CryptographicOperations.FixedTimeEquals comparison per publisher;
    // SkillBundleSigning.VerifyBundleSignature checks Manifest.Publisher matches SkillId prefix
    // AND trustStore.IsTrustedSigner(publisher, pubBytes) before verifying Ed25519 signatures.
}
```

### 3.5 `ORLEANSEXP005` Removal & Architecture Ratchet (`#1081` + `#1097`)

```csharp
// tests/IntoChat.Architecture.Tests.Unit/AutoUpdateAndHygieneRatchetFacts.cs
// Assert 0 occurrences of "ORLEANSEXP005" across all *.csproj / *.props files.
// Assert 0 occurrences of "NonDestructiveBrainCustodyMigrator" and "intochat-first-party-skill-ed25519-publisher-v1" in source.
```

---

## 4. Unit & Security Test Matrix

| Test Class | Required Assertions |
| --- | --- |
| `LoopbackAndForwardedHeadersFacts.cs` | Rejects all 5 forwarding headers (`X-Forwarded-For`, `Forwarded`, `X-Real-IP`, `CF-Connecting-IP`, `X-Original-For`); rejects `RemoteIpAddress == null` without valid UDS peer; accepts IPv4-mapped IPv6 loopback `::ffff:127.0.0.1`; rejects `0.0.0.0/0` & `::/0` CIDRs; blocks non-loopback `POST /drain`. |
| `ArtCraftWebEndpointsAuthFacts.cs` | Rejects unauthenticated `/bridge`, `/api/artcraft/leased-file`, `/api/artcraft/lease-folder`, and cross-brain workspace file access; succeeds with valid presence cookie from `POST /identity/presence/exchange`. |
| `CapabilityGrantVerifierFacts.cs` | Default constructor denies untrusted issuer (fail-closed); rejects `IssuedAtUtc > now + 5m` (`NotYetValid`); rejects `ExpiresAtUtc <= IssuedAtUtc`; accepts allow-listed issuer; pins owner SPKI in `FileSystemMeshShardStore` and maps mismatch to HTTP 403. |
| `SkillBundleSigningTrustFacts.cs` | Rejects self-signed bundle under `Empty` trust store; rejects mismatched `Manifest.Publisher` vs `SkillId` prefix; accepts bundle signed by configured trusted signer; verifies `AppAuthoringService` ephemeral trust store works. |
| `AutoUpdateAndHygieneRatchetFacts.cs` | Asserts 0 occurrences of `ORLEANSEXP005` in `.csproj`/`.props` and 0 occurrences of deleted dead-code / hardcoded Ed25519 seed string. |

---

## 5. Mandatory 100% Delivery Verification Gate & Pitfalls

```powershell
# 1. Full Release build (sequential, never overlap builds on Windows)
dotnet build IntoChat.slnx -c Release -p:UseSharedCompilation=false

# 2. Architecture ratchets
dotnet test --project tests/IntoChat.Architecture.Tests.Unit/IntoChat.Architecture.Tests.Unit.csproj -c Release --no-build

# 3. Affected unit & software tests (MTP — repeat --filter-class, never use |)
dotnet test --project tests/IntoChat.Tests.Unit/IntoChat.Tests.Unit.csproj -c Release --no-build -- --filter-class "*LoopbackAndForwardedHeaders*" --filter-class "*CapabilityGrantVerifier*" --filter-class "*Wave8PersonalAead*"
dotnet test --project software/artcraft/suite/ArtCraft.Software.Suite.csproj -c Release --no-build -- --filter-class "*ArtCraftWebEndpointsAuth*"
dotnet test --project software/intochat/marketplace/IntoChat.Software.Marketplace.csproj -c Release --no-build -- --filter-class "*SkillBundleSigningTrust*"

# 4. Native AOT check
dotnet publish os/IntoChat.Kernel/IntoChat.Kernel.csproj -c Release -p:IntoChatOSAot=true -p:UseSharedCompilation=false -p:DebugType=none

# 5. Cross-repo Cloud parity (mandatory for CapabilityGrantVerifier changes)
dotnet build E:\intochat\cloud\IntoChat.Cloud.slnx -c Release -p:UseSharedCompilation=false
dotnet test --project E:\intochat\cloud\tests\IntoChat.Cloud.Tests.Unit\IntoChat.Cloud.Tests.Unit.csproj -c Release --no-build
```

- **Live Runtime Check:** Boot `intochat (IntoChat.Launcher)`, verify `POST /identity/presence/exchange` mints the presence cookie, open an ArtCraft studio window, and confirm `/artcraft/{studio}/bridge` connects cleanly with zero HTTP 401 loops or unhandled exceptions.
- **Pitfalls:**
  - Never run concurrent `dotnet build`/`publish` invocations on Windows (`artifacts/bin` PDB locks / `VBCSCompiler` CS2012).
  - Preserve `storage://` URI handling in `ArtCraftWebEndpoints.cs` and keep `host.html` cleanly formatted.
  - Zero `.ConfigureAwait(false)` in `MarketplaceCatalog` grain (`DB0050`); zero `DateTime.UtcNow` / `DateTimeOffset.Now` (`RS0030` — inject `TimeProvider`).
