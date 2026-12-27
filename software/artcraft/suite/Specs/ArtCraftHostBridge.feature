Feature: ArtCraft Hub & craft-web-host Direct Ctrl+S Disk Save

  Scenario: Ctrl+S in FigCraft writes atomically back to the opened leased disk file without Downloads
    Given a leased document "demo.figcraft" is opened in ArtCraftStudio "figcraft"
    When the studio emits "figcraft:save" with updated bytes
    Then the leased document is updated atomically in-place and FastCDC rollback CID is recorded
    And "figcraft:saved" is confirmed and ArtCraft save latency telemetry is recorded

  Scenario: ArtCraftHubScreen renders All Apps and Recent Files with official studio icons and zero EmptyState stubs
    When the owner opens "app.artcraft"
    Then the ArtCraft Hub shows "All Apps (17)", "Recent Files", "craft-web-host", and 0 EmptyState nodes
    And ArtCraftSettingsContributor registers under SettingsSectionId.ArtCraft
