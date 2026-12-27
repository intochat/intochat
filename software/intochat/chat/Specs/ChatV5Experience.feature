Feature: Chat UI v5 Provider Router, Clean Sidebar & Inline Neuron Cards

  Scenario: ChatScreen renders clean 2-item sidebar footer and Provider Router popover
    Given a live ChatScreen is opened for the owner
    Then the ChatScreen sidebar contains "btn:command-center" and "btn:owner-profile" without studio clutter
    When the owner opens the Provider Router popover in ChatScreen
    Then the ChatScreen popover shows "IntoChat Auto (Smart Router)" and configured providers before unconfigured ones

  Scenario: Conversation persists TaskProgressCard, HyperlinkPill, and inline Neuron UI cards with telemetry
    Given a fresh chat workspace for the owner
    When an assistant reply streams TaskProgressUpdated and completes with a GridCraft hyperlink and ChartCard
    Then the conversation page contains the TaskProgressCard, "@Book1.xlsx" hyperlink with "gridcraft.png", and the ChartCard
    And Chat telemetry counters "intochat.chat.messages.sent" and "intochat.chat.cards.rendered" are recorded
