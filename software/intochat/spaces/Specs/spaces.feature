Feature: Encrypted Community & Team Spaces (intochat/spaces)

  Scenario: Signed invite tokens enforce role boundaries and reject forged/expired joins
    Given "alice" creates Space "IntoChat Core" and issues a Member invite token expiring in 1 hour
    When "bob" joins using the signed invite token
    Then "bob" is added with role "Member" and cannot escalate to "Owner" or create Admin channels
    When "mallory" attempts to join with a tampered role=Owner token
    Then JoinWithSignedInviteAsync rejects the call with UnauthorizedAccessException

  Scenario: Crystallizing a channel skill stores grounded transcript in ICasStore
    When "alice" crystallizes channel "#general" into skill "Release Checklist"
    Then the returned CrystallizedSkill carries a valid ShardCid readable from ICasStore

  Scenario: Spaces enforces SharedRoomOnly Room Assistant and generates signed E2EE invite link
    Given the owner opens "app.spaces" in channel "#design-v5"
    When the owner clicks "Invite People"
    Then "modal:invite-people" displays a signed E2EE mesh invite link
    And Room Assistant authority in "#design-v5" is strictly SharedRoomOnly
