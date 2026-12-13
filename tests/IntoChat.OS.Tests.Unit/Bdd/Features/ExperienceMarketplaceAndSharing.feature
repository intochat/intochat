Feature: Experience Marketplace And Friend Sharing
  Fresh Brains start with zero ArtCraft dock clutter, install SHA-256-locked Experiences from the Marketplace,
  and share Experience cards across @handle friend connections with explicit recipient consent.

  Scenario: Fresh Brain installs Creative Studio Experience from Marketplace with SHA-256 approval
    Given a fresh Marketplace and Friends test environment
    Then the fresh Brain dock contains zero ArtCraft apps
    And Marketplace lists shipped Experience "into-chat/creative-studio"
    When owner opens SHA-256 consent and installs Experience "into-chat/creative-studio" in Marketplace
    Then Experience "into-chat/creative-studio" is installed in "owner" Brain
    And CreativeStudioApp screen "creative-studio" is active in "owner" Brain
    And all 4 Creative Studio behavior scripts are mounted and running in "owner" Brain

  Scenario: Alice connects with Bob by @handle and shares an Experience card in DM for Bob to install
    Given a fresh Marketplace and Friends test environment
    And "alice" claims public handle "@alice" and publishes Experience "alice/standup-digest"
    And "bob" claims public handle "@bob"
    When "alice" sends a friend request to "@bob"
    And "bob" accepts the pending friend request from "@alice"
    And "alice" shares Experience "alice/standup-digest" in DM with "bob"
    Then "bob" sees the shared DM Experience card for "alice/standup-digest" with Installed false and active Marketplace consent CTA
    When "bob" opens the DM card CTA and approves SHA-256 rights for "alice/standup-digest" in Marketplace
    Then Experience "alice/standup-digest" is installed and running in "bob" Brain
