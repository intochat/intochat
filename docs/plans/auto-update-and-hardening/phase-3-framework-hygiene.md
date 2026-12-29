# Phase 3 — Orleans 10.4, Microsoft Agent Framework 1.29, MEAI 11.1 & .NET 11 Hygiene

> **Goal:** Align IntoChat with Microsoft Learn and official `.NET 11`, `Orleans 10.4`, `Microsoft.Extensions.AI 11.1`, and `Microsoft.Agents.AI 1.29` best practices; delete unused alpha packages, fake wrappers, and pre-.NET-11 casts; lock every fix with permanent ArchUnit ratchets.

---

## 1. Microsoft Orleans (`10.4.2`) Fixes

1. **`[StatelessWorker]` on `Assistant` + Non-Blocking Cancellation (`software/intochat/assistant/Internal/Assistant.cs`):**
   - Add `[StatelessWorker]` to `Assistant` (matching the Slice 4 assistant proposal) so `CancelTurnAsync` never queues behind an active `StartTurnAsync` on a single-threaded non-reentrant activation.
   - Ensure `CancelTurnAsync` cancels via `AgentTurnWorkQueue` as well as any local linked token.
2. **Restore Sane Orleans RPC Timeouts (`os/IntoChat.Kernel/Hosting/RuntimeHostStorageConfiguration.cs`):**
   - Reduce `SiloMessagingOptions.ResponseTimeout` and `ClientMessagingOptions.ResponseTimeout` from `TimeSpan.FromMinutes(15)` to `TimeSpan.FromMinutes(2)` so real grain deadlocks surface instead of hanging silently.
3. **Delete Unused Alpha Packages & Global Experimental Suppressions:**
   - Remove `Microsoft.Orleans.DurableJobs`, `Microsoft.Orleans.Journaling`, and `Microsoft.Orleans.Journaling.AzureStorage` (`10.4.2-alpha.1`) from `Directory.Packages.props`, `os/IntoChat.Kernel/IntoChat.Kernel.csproj` (also remove `<TrimmerRootAssembly Include="Orleans.Journaling" />`), and `software/microsoft/orleans/Microsoft.Software.Orleans.csproj`.
   - Remove global `ORLEANSEXP001;ORLEANSEXP002;ORLEANSEXP003;ORLEANSEXP004;ORLEANSEXP005` from `Directory.Build.props` (and `ORLEANSEXP005` from `IntoChat.Kernel.csproj` / `IntoChat.OS.csproj` if no longer triggered).
   - Remove unused `Microsoft.Orleans.{Clustering,Persistence,Reminders}.AdoNet` pins from `Directory.Packages.props` if Passenger `find_in_files` confirms zero references.
4. **Secure Orleans Dashboard (`software/microsoft/orleans/OrleansSoftware.cs`):**
   - Apply the same `ICallerAmbient` auth endpoint filter used in `MapDashboard` to `MapEndpoints` (or remove the duplicate unguarded `MapOrleansDashboard` call).

---

## 2. Microsoft Agent Framework (`1.29.0`) & MEAI (`11.1.0`) Fixes

1. **Replace Hand-Rolled `AnthropicMessagesSseChatClient` with Official `Anthropic` SDK:**
   - Add official `Anthropic` NuGet package to `Directory.Packages.props` and `software/intochat/assistant/IntoChat.Software.Assistant.csproj`.
   - In [ProviderHttpClients.cs](../../../software/intochat/assistant/Internal/Providers/ProviderHttpClients.cs), construct `AnthropicClient` using the Ring-0 egress `AnthropicHttpClient.Http` (preserving `SecretHeaderBinding.Header("x-api-key", "provider.anthropic.api_key")` with zero plaintext API keys in app memory!) and call `.AsIChatClient(model)` → `BuildGuardedChatClient(...)`.
   - **Delete** the hand-rolled `AnthropicMessagesSseChatClient` class (~100 LOC) that silently dropped `options.Tools`, `FunctionCallContent`, `FunctionResultContent`, and `DataContent`.
2. **`TurnPipeline.cs` Observability & Guardrails ([software/intochat/assistant/Internal/TurnPipeline.cs](../../../software/intochat/assistant/Internal/TurnPipeline.cs)):**
   - Inject `ILogger<TurnPipeline>?` and log structured warnings in `LoadOrCreateSessionAsync` and `PersistSessionAsync` instead of empty `catch (Exception ex) { _ = ex; }` blocks.
   - Ensure `ChatOptions` sets explicit `MaxOutputTokens` and optional `Temperature` from `AssistantOptions`.
3. **`CompositeEmbeddingGenerator.cs` (`software/intochat/assistant/Internal/Capabilities/CompositeEmbeddingGenerator.cs`):**
   - Implement `IEmbeddingGenerator<string, Embedding<float>>` (so it composes with MEAI middleware like `.AsBuilder().UseOpenTelemetry()`).
   - Remove the unused `using OllamaSharp;` and misleading docstring claim about Ollama fallback (or implement the Ollama embedding call honestly behind DI).
4. **`PgVectorHybridStore.cs` & Honest Vector Ratchet ([software/intochat/memory/Internal/PgVectorHybridStore.cs](../../../software/intochat/memory/Internal/PgVectorHybridStore.cs)):**
   - Add `minSimilarityScore` threshold filtering to `SearchAsync` (default `0.2f` or configurable) so irrelevant hits are never returned.
   - Bound the non-pgvector SQL fallback query (`LIMIT` / recent window) so it never loads an unbounded table into RAM.
   - Remove the fake `: VectorStore` base class whose `GetCollection` / `GetDynamicCollection` throw `NotSupportedException` with `[RequiresDynamicCode]` / `[RequiresUnreferencedCode]`, and update [WaveBPersistenceAndVectorRatchetFacts.cs](../../../tests/IntoChat.Architecture.Tests.Unit/WaveBPersistenceAndVectorRatchetFacts.cs) to assert `IVectorIndex` + `memory_vectors` + `minSimilarityScore` honestly.

---

## 3. `.NET 11` (`net11.0`) & Codebase Hygiene

1. **Adopt `.NET 11` `JsonSerializerOptions.GetTypeInfo<T>()` / `TryGetTypeInfo<T>(out _)`:**
   - Replace all 12 `(JsonTypeInfo<T>)options.GetTypeInfo(typeof(T))` casts in [sdk/IntoChat/Contracts/AotJsonConverters.cs](../../../sdk/IntoChat/Contracts/AotJsonConverters.cs) with `options.GetTypeInfo<T>()`.
   - Replace casts in:
     - [os/IntoChat.OS/Provisioning/Mcp/GrainVaultTokenCache.cs](../../../os/IntoChat.OS/Provisioning/Mcp/GrainVaultTokenCache.cs#L27)
     - [os/IntoChat.OS/Provisioning/Mcp/McpClientSession.cs](../../../os/IntoChat.OS/Provisioning/Mcp/McpClientSession.cs#L22)
     - [os/IntoChat.Kernel/Mcp/Tools/McpToolResults.cs](../../../os/IntoChat.Kernel/Mcp/Tools/McpToolResults.cs#L23)
     - [framework/src/DigitalBrain.Engine/Serialization/EngineJsonContext.cs](../../../framework/src/DigitalBrain.Engine/Serialization/EngineJsonContext.cs#L66-L69) (remove redundant cast on `Options.GetTypeInfo<T>()`).
2. **Fix Broken `examples/` Project References:**
   - Update `#:project` directives in `examples/review-pull-requests.cs`, `examples/scrum-master.cs`, and `examples/write-poems.cs` to point to the current single-`.csproj` software projects (`IntoChat.Software.Chat.csproj`, `IntoChat.Software.Memory.csproj`) so Passenger MCP loads the workspace cleanly with zero warnings.
3. **Permanent ArchUnit Ratchets (`tests/IntoChat.Architecture.Tests.Unit/`):**
   - Lock:
     - Zero `Microsoft.Orleans.DurableJobs` / `Microsoft.Orleans.Journaling` alpha references while unused.
     - `ClientPlatformTargets.VelopackChannel` is RID-scoped (`win-x64`, `linux-x64`, `osx-arm64`).
     - Zero `(JsonTypeInfo<T>)` casts on `GetTypeInfo(typeof(T))` in `sdk/` and `os/`.
     - `IntoChat.OS` references `Velopack` and calls `VelopackApp.Build().Run()`.

---

## 4. Success Criteria (Phase 3)

- [ ] `dotnet build IntoChat.slnx -c Release` passes with 0 warnings and 0 errors.
- [ ] `IntoChat.Architecture.Tests.Unit` passes 100% including all new ratchets.
- [ ] `IntoChat.Software.Assistant`, `IntoChat.Software.Memory`, `Microsoft.Software.Orleans`, and `IntoChat.Tests.Unit` pass 100%.
- [ ] Passenger MCP `diagnostics` reports 0 errors on all modified projects, and `examples/*.cs` no longer emit missing-csproj warnings.
