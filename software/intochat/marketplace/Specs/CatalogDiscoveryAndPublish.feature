Feature: Marketplace catalog discovery and publishing
  MarketplacePackage exposes canonical HostTrusted descriptor metadata and explicit neuron types.

  Scenario: MarketplacePackage descriptor declares canonical id, HostTrusted isolation, and MarketplaceCatalog
    Given the Marketplace software package descriptor
    Then the marketplace package id is "intochat/marketplace"
    And the marketplace isolation is HostTrusted
    And the marketplace descriptor declares neuron "MarketplaceCatalog"
