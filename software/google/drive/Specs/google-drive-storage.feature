Feature: Google Drive as a Native IntoChat IStorage Mount (google/drive)
  Background:
    Given "alice" boots GoogleDriveSoftware with OAuth secret slot "oauth_token" configured

  Scenario: Mounting Google Drive exposes roots, paginated folder listing, and byte-range reads through IStorage
    When "alice" lists roots of "storage://gdrive/"
    And reads bytes 0..15 of file "Q4-Strategy.md" from "storage://gdrive/Board/"
    Then the returned content matches the exact 16-byte range with media type "text/markdown"

  Scenario: Writing a file through WritePlan emits StorageItemChanged for reactive Memory re-indexing
    When "alice" writes "Updated budget" to "storage://gdrive/Board/budget.md"
    Then a "storage.item.changed" signal is emitted for URI "storage://gdrive/Board/budget.md"

  Scenario: Missing OAuth secret slot surfaces SecretNotConfiguredException instead of raw HTTP 401
    Given "alice" revokes secret slot "oauth_token"
    When "alice" lists roots of "storage://gdrive/"
    Then the call fails with SecretNotConfiguredException for slot "oauth_token"

  Scenario: Google Drive contributes Files & Custody settings and official ConnectorDescriptor
    Then GoogleDriveSoftware exposes Files settings contributor and brand asset "assets/icons/brands/gdrive.png"
