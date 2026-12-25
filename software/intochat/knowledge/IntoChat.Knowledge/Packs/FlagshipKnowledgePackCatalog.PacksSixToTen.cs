namespace IntoChat.Knowledge.Packs;

public static partial class FlagshipKnowledgePackCatalog
{
    public const string DevContainerSecOpsPackId = "intochat/kp-devcontainer-secops-custody";
    public const string PolyglotDataPackId = "intochat/kp-polyglot-persistence-data-engineering";
    public const string FlutterSduiPackId = "intochat/kp-flutter-sdui-desktop-craft";
    public const string AutonomousSwePackId = "intochat/kp-autonomous-swe-verification-egm";
    public const string MultimodalMcpPackId = "intochat/kp-multimodal-creative-mcp-orchestration";

    private static readonly PackSpec[] SpecsSixToTen =
    [
        new(DevContainerSecOpsPackId, "DevContainer, SecOps & Custody", "secops.custody", "ai.decision-gate", "IDecisionGate",
            "secops:ring0-custody", "Isolate Ring-0 kernel custody from untrusted sandbox execution and external secrets.",
            "secops:ephemeral-sandbox", "Execute untrusted scripts inside ephemeral least-privilege containers with read-only mounts.",
            "secops:anti-secret-leak", "Reject plaintext credentials, host root mounts, and privileged container escapes.",
            "recipe:secops-sandbox-custody", "enforce ring zero container custody and ephemeral sandbox secret isolation",
            "rule:secops-zero-privilege", "ctx.IsReadOnlyRootFs && !ctx.IsPrivileged && !ctx.ContainsPlaintextSecret",
            "script:secops-guard", "Brain.On<DecisionStimulus>(s => s.Domain == \"kp.secops-custody\");",
            "Feature: Ring-0 DevContainer Custody\n  Scenario: Block privileged container escalation\n    Given a sandbox container launch request\n    When least-privilege custody policy is enforced\n    Then bind read-only rootfs and inhibit privileged host mounts",
            "kp.secops-custody", "action:enforce-sandbox-custody", 0.016),

        new(PolyglotDataPackId, "Polyglot Persistence & Data Engineering", "data.polyglot", "ai.knowledge-graph", "IKnowledgeGraph",
            "data:event-sourced-projection", "Separate append-only event logs from idempotent read projections and vector indexes.",
            "data:csr-graph-snapshot", "Persist sparse adjacency graphs in compact binary CSR snapshots with checksum verification.",
            "data:anti-unindexed-scan", "Reject unindexed full-table scans and non-idempotent schema migrations in production.",
            "recipe:polyglot-storage-routing", "route polyglot persistence across csr graph snapshots and idempotent projections",
            "rule:data-idempotent-migration", "ctx.HasChecksum && ctx.IsIdempotent && !ctx.HasFullTableScan",
            "script:data-guard", "Brain.On<DecisionStimulus>(s => s.Domain == \"kp.polyglot-data\");",
            "Feature: Polyglot Persistence Integrity\n  Scenario: Enforce checksummed CSR snapshots and idempotent projections\n    Given a multi-store persistence pipeline\n    When writing graph or projection state\n    Then verify binary checksums and inhibit unindexed scans",
            "kp.polyglot-data", "action:verify-polyglot-snapshot", 0.017),

        new(FlutterSduiPackId, "Flutter SDUI & Desktop Craft", "ui.flutter-sdui", "ai.resonance-field", "IResonanceField",
            "sdui:declarative-schema", "Render server-driven UI trees from versioned typed widget schemas with zero eval.",
            "sdui:desktop-focus-accessibility", "Preserve keyboard navigation, focus traversal, and 60fps frame budgets on desktop.",
            "sdui:anti-jank-rebuild", "Reject unbounded full-tree rebuilds and blocking main-isolate I/O in Flutter widgets.",
            "recipe:flutter-sdui-render", "render typed flutter server driven ui tree with desktop focus accessibility",
            "rule:sdui-frame-budget", "ctx.FrameTimeMs <= 16.6 && ctx.UsesTypedSchema && !ctx.BlocksMainIsolate",
            "script:sdui-guard", "Brain.On<DecisionStimulus>(s => s.Domain == \"kp.flutter-sdui\");",
            "Feature: Flutter SDUI Desktop Craft\n  Scenario: Render typed SDUI schema within frame budget\n    Given a versioned server-driven UI payload\n    When hydrating desktop widgets\n    Then preserve focus traversal and inhibit blocking main-isolate I/O",
            "kp.flutter-sdui", "action:render-typed-sdui-tree", 0.020),

        new(AutonomousSwePackId, "Autonomous SWE Verification & EGM", "eng.autonomous-swe", "ai.decision-gate", "IDecisionGate",
            "swe:two-gate-verification", "Verify every autonomous code slice with static diagnostics, architecture ratchets, and tests.",
            "swe:egm-evidence-gate", "Require deterministic reproduction evidence before marking any engineering gate green.",
            "swe:anti-unverified-claim", "Reject unverified completion claims, skipped tests, and suppressed compiler warnings.",
            "recipe:autonomous-swe-gate", "verify autonomous software engineering slice with deterministic ratchet tests",
            "rule:swe-zero-warnings", "ctx.Errors == 0 && ctx.Warnings == 0 && ctx.AllTestsPassed",
            "script:swe-guard", "Brain.On<DecisionStimulus>(s => s.Domain == \"kp.autonomous-swe\");",
            "Feature: Autonomous SWE Evidence Gate\n  Scenario: Enforce zero-warning build and ratchet verification\n    Given an autonomous implementation slice\n    When evaluating completion criteria\n    Then require green diagnostics and inhibit unverified claims",
            "kp.autonomous-swe", "action:enforce-egm-verification", 0.013),

        new(MultimodalMcpPackId, "Multimodal Creative & MCP Orchestration", "ai.multimodal-mcp", "ai.resonance-field", "IResonanceField",
            "mcp:typed-tool-contract", "Invoke MCP tools through explicit typed schemas with bounded timeouts and audit trails.",
            "mcp:multimodal-grounding", "Ground audio, image, and document streams into canonical zettel anchors before synthesis.",
            "mcp:anti-unbounded-fanout", "Reject unbounded recursive tool fan-out and unvalidated external side effects.",
            "recipe:multimodal-mcp-flow", "orchestrate typed mcp tool contracts with multimodal stream grounding",
            "rule:mcp-bounded-orchestration", "ctx.HasTimeout && ctx.HasTypedSchema && !ctx.IsUnboundedFanout",
            "script:mcp-guard", "Brain.On<DecisionStimulus>(s => s.Domain == \"kp.multimodal-mcp\");",
            "Feature: Multimodal MCP Orchestration\n  Scenario: Bound tool fan-out with typed schemas\n    Given a multimodal creative workflow\n    When dispatching MCP tool invocations\n    Then enforce typed contracts and inhibit unbounded fan-out",
            "kp.multimodal-mcp", "action:orchestrate-bounded-mcp", 0.022),
    ];
}
