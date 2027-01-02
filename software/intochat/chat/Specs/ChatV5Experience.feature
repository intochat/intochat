Feature: Chat UI v5 Provider Router, Clean Sidebar & Inline Neuron Cards

  Scenario: ChatScreen renders clean 2-item sidebar footer and Provider Router popover
    Given a live ChatScreen is opened for the owner
    Then the ChatScreen sidebar contains "btn:command-center" and "btn:owner-profile" without studio clutter
    When the owner opens the Provider Router popover in ChatScreen
    Then the ChatScreen popover shows "IntoChat Auto" and the ProviderModelPicker

  Scenario: Manage AI Providers closes the picker and opens Settings on the AI pane
    Given a fresh chat workspace for the owner
    And the owner opens the chat screen of that workspace
    And the owner opens the model picker in that chat screen
    When the owner presses Manage AI Providers in the model picker
    Then the chat screen accepts the action and closes the model picker
    And the owner's shell is asked once to open "settings/ai"

  Scenario: Conversation persists TaskProgressCard, HyperlinkPill, and inline Neuron UI cards with telemetry
    Given a fresh chat workspace for the owner
    When an assistant reply streams TaskProgressUpdated and completes with a GridCraft hyperlink and ChartCard
    Then the conversation page contains the TaskProgressCard, "@Book1.xlsx" hyperlink with "gridcraft.png", and the ChartCard
    And Chat telemetry counters "intochat.chat.messages.sent" and "intochat.chat.cards.rendered" are recorded
