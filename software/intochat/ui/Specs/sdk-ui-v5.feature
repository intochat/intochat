Feature: IntoChat SDK UI v5 Nodes, Zero-Emoji Validation & Cross-Software Discovery

  Scenario: ViewValidation rejects raw Unicode emoji tofu in Screen node trees
    Given a Screen renders a Button whose label contains a Unicode emoji "🎙"
    When ScreenViewCodec validates the rendered View
    Then validation fails with a clear error requiring a Lucide vector icon name instead of emoji

  Scenario: ViewValidation permits multilingual CJK text and UI typography punctuation
    Given a Screen renders a Button labeled "日本語 · Ctrl + /"
    When ScreenViewCodec validates the rendered View
    Then validation succeeds without error

  Scenario: Screen<TState> emits IntoChatTelemetry counters on Render and Dispatch
    Given a test Screen is activated and receives a signal in "InMemory" mode
    Then "intochat.screen.renders" and "intochat.screen.actions" counters increment by at least 1

  Scenario: Screen<TState> emits IntoChatTelemetry counters in OrleansTestCluster
    Given a test Screen is activated and receives a signal in "OrleansTestCluster" mode
    Then "intochat.screen.renders" and "intochat.screen.actions" counters increment by at least 1
