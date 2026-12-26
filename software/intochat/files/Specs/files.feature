Feature: OS File Manager & Confined Local Disk Storage (intochat/files)

  Scenario: Browsing mounts unifies local disk, IntoChat Cloud, and Google Drive
    Given "alice" has consented root "Projects" and mounted "storage://gdrive/"
    When "alice" lists mounts in IFilesExplorer
    Then mounts include "storage://local/", "storage://cloud/", and "storage://gdrive/"

  Scenario: HardDenyList blocks access to sensitive host directories
    Given "alice" has consented root "Projects" and mounted "storage://gdrive/"
    When "alice" attempts to read "storage://local/.ssh/id_ed25519" or "storage://local/.intochat/custody/vault.db"
    Then LocalDiskStorage rejects the call with ConfinementDenied

  Scenario: Atomic cross-drive copy streams bytes from Google Drive to Local Disk
    Given "alice" has consented root "Projects" and mounted "storage://gdrive/"
    And "storage://gdrive/Specs/arch.md" contains "# Architecture"
    When "alice" copies "storage://gdrive/Specs/arch.md" to "storage://local/Projects/"
    Then "storage://local/Projects/arch.md" exists with identical SHA-256 and emits "storage.item.changed"
