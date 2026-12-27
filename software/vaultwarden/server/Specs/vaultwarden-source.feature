Feature: Vaultwarden Server — Zero-Plaintext External Secret Source

  Scenario: Vaultwarden returns only opaque SecretRef descriptors
    When "alice" lists items from Vaultwarden org "personal"
    Then Vaultwarden returns opaque SecretRef descriptors only

  Scenario: Vaultwarden registers Vault settings contributor and connector descriptor
    When "alice" inspects Vaultwarden settings and connector metadata
    Then Vaultwarden contributes to Settings section "Vault" with brand "assets/icons/brands/vaultwarden.png"
