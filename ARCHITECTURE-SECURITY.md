# IntoChat Security & Privacy Architecture

This document describes the cryptographic custody, encrypted sync, invite authentication, skill sandboxing, and local-first audio defaults enforced by IntoChat OS.

---

## 1. Local-First Data & Zero-Retention Audio Default

- **On-device storage by default:** Conversations, calendar imports, meeting transcripts, and the `relate.rl` Cypher graph (`RelateDB`) live on the user's local disk.
- **Zero-retention local audio default:** Audio capture and transcription default to **100% on-device Whisper** (or user-configured local Ollama / BYOK). **Zero bytes of audio** are uploaded to IntoChat servers unless the user explicitly opts into cloud capture (e.g., zero-retention Groq Whisper tier).
- **No lock-in:** Users can export `relate.rl` meetings, topics, speakers, and `[:SUPERSEDES]` decisions to plain Markdown or SQLite at any time.

---

## 2. Key Custody & `pin-vault4`

- **Hardware/OS-backed custody (`IMasterKeyCustody`):** Root key material is wrapped and unwrapped through `IMasterKeyCustody` (backed by the Rust `pin-vault4` Schema v2 daemon on desktop/Sovereign OS).
- **Bounded IPC receiver (`PinVaultReceiverServer`):** Every incoming Unix domain socket / named-pipe connection to `PinVaultReceiverServer` is bounded with a **5-second read timeout** so stalled clients cannot block the accept loop, and `TryBindUnixListener` handles `SocketException` cleanly under live contention.
- **Fail-closed requirement:** Cryptographic paths never fall back to deterministic public strings (such as `brainId` or `spaceId`) when custody or trust stores are absent.

---

## 3. Cloud & Mesh VFS Encryption (HKDF `vfs-v1`)

Implemented in `DefaultCloudVfsBackendResolver` (`src/IntoChat.OS.Core/Contexts/Infrastructure/Storage/Vfs/DefaultCloudVfsBackendResolver.cs`):

1. **Root key wrapping:** A random 32-byte per-brain VFS root key is generated via `RandomNumberGenerator.GetBytes(32)` and immediately wrapped via `IMasterKeyCustody.Wrap(brainId.Value, "vfs-v1-root", raw)`, zeroing the plaintext buffer in `finally`.
2. **HKDF-SHA256 derivation:** When resolving `MeshPeerCasVfsBackend` or `CloudMeshShardVfsBackend`, the root key is unwrapped, derived with `HKDF.DeriveKey(HashAlgorithmName.SHA256, rootKey, 32, info: "vfs-v1|{brainId.Value}")`, and zeroed immediately.
3. **Fail-closed custody & signing:**
   - Missing `IMasterKeyCustody` throws `InvalidOperationException` (no `SHA256(brainId)` fallback).
   - Missing `DynamicMeshTrustStore` throws `InvalidOperationException` (no unsigned mesh/cloud requests); requests are signed with `trustStore.ExportLocalSigningKeyCopy`.
4. **Ciphertext CID persistence (`VfsManifestCatalog`):** `VfsChunkRef` persists `CipherCid` when `CloudMeshShardVfsBackend` and `MeshPeerCasVfsBackend` seal chunks, and `GetChunkAsync` reads by `CipherCid` so evicted chunks hydrate reliably across restarts and multi-device sync.
5. **S3/R2 credential isolation (`S3CompatibleVfsBackend`):** S3/Cloudflare R2 credentials are resolved from the custody/secret resolver (or explicit `INTOCHAT_S3_*` environment variables), never embedded in endpoint URLs.

---

## 4. Space Invite Authentication (`SpaceInviteUri`)

Implemented in `SpaceInviteUri` (`src/IntoChat.OS.Core/Contexts/Workspace/Spaces/SpaceInviteUri.cs`) and `SpaceNeuron`:

- **Random per-space HMAC secret:** Each space stores a random 32-byte HMAC-SHA256 signing secret in `SpaceState` (excluded from exported snapshots). Deterministic public-string fallbacks (`SHA256("space-host-key:...")`) are removed.
- **Strict validation:**
  - `Generate` and `Verify` reject empty signing secrets and forbid granting `SpaceRole.Owner` via invite URIs.
  - Invite TTL is bounded to `1s..30d` (default `7d`); expired tokens are rejected.
  - Token comparison uses `CryptographicOperations.FixedTimeEquals`.
- **Host-verified redemption:** `SpaceDirectoryNeuron.JoinByInvite` routes foreign joins through `SpaceNeuron.RedeemInvite`, which verifies the HMAC token against the space's private secret before calling `UpsertMember`.

---

## 5. Fail-Closed Skill & Rule Sandboxing

- **Fail-closed `SandboxedRuleExpressionEvaluator`:** Non-declarative C# `RuleExpression` scripts require an active `IRoslynSandboxBridge` (or `IRoslynSandboxBridge.TestDefault` in tests). When no sandbox bridge is available, evaluation fails closed and returns `(Valid: false, Abstained: true)`—never falling back to in-process compilation.
- **Process & network isolation (`IntoChat.OS.Sandbox`):** Untrusted `.intochatskill` assemblies are verified by `PeMetadataSafetyVerifier` (`<= 1 MiB` PE ceiling, strict metadata/symbol checks) and executed inside `IntoChat.OS.Sandbox` with network isolation (`--unshare-net`).

---

## 6. Vulnerability Reporting

To report a security issue, email `vlad@intochat.io` with reproduction steps. Do not open public GitHub issues for unpatched custody, VFS, or sandbox vulnerabilities.
