Feature: SHA-Pinned Supply Chain, Hardware Tiers and Enterprise Policy
  Scenario: HardwareTierSelector maps device profiles to Tiers 0 through 4 accurately
    Given representative hardware profiles for 8 GB CPU, 16 GB Mac, 16 GB NPU, 12 GB VRAM, 24 GB VRAM, and DGX Spark
    When HardwareTierSelector classifies each profile
    Then the assigned tiers are Tier0, Tier1, Tier1, Tier2, Tier3, and Tier4

  Scenario: Community default allows uncensored models while PreferApacheOnly swaps LFM3 to Apache-2.0
    Given a 16 GB laptop hardware profile
    When selecting default manifests under community default and under PreferApacheOnly enterprise policy
    Then community default includes uncensored Light model and PreferApacheOnly swaps Light to an Apache-2.0 model
