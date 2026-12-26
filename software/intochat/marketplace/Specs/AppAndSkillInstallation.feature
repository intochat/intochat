Feature: Marketplace app and skill installation
  MarketplaceCatalog upserts and lists published listings cleanly.

  Scenario: Upserting a listing makes it discoverable and removable
    Given an in-memory MarketplaceCatalog grain
    When listing "intochat" named "gridcraft" version "1.0.0" is upserted
    Then MarketplaceCatalog lists "intochat/gridcraft"
    When listing "intochat" named "gridcraft" is removed
    Then MarketplaceCatalog no longer lists "intochat/gridcraft"
