Feature: Lottie Creator Capability Pack
  As an IntoChat OS user
  I want @lottie-creator to author 4-tone cel-shaded 700x700 @ 60fps .lottie animations
  So that interactive state animations are verified on dark mode before delivery

  Scenario: Create cel-shaded Lottie animation with state markers and dark-mode QA
    Given @lottie-creator is mounted with access to VectorCraft and EffectCraft
    When a user routes "@lottie-creator animate a celebratory sparkle badge"
    Then VectorCraft builds the 4-tone cel-shaded 700x700 vector layers
    And EffectCraft rigs 60fps keyframes with named comp.addMarker segments
    And EffectCraft runs render_frame PNG QA against #0D1117 dark-mode background
    And @lottie-creator posts the verified deliverable summary to the conversation
