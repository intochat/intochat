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

  Scenario: Files Explorer lists Local PC and Google Drive files with associated app icons and Source badges
    Given "Downloads" contains "Book1.xlsx" and Google Drive mount contains "Q4_Targets.pdf"
    When the owner opens "app.files"
    Then "Book1.xlsx" shows icon "gridcraft.png", source badge "Local · Downloads", and action "Open in GridCraft"
    And "Q4_Targets.pdf" shows icon "pdfcraft.png" and source badge "Google Drive"

  Scenario: Faceted filtering, List/Grid toggle, and Rich Inspector metadata
    Given "Downloads" contains "Book1.xlsx" and Google Drive mount contains "Q4_Targets.pdf"
    When the owner opens "app.files"
    And the owner filters "app.files" by "Spreadsheets", selects "Book1.xlsx", and switches to "grid" view
    Then only "Book1.xlsx" is shown in Thumbnail Grid mode and the inspector displays its SHA-256 and Custody lease
