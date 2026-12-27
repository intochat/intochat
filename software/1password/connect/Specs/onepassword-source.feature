Feature: 1Password Connect — Zero-Plaintext External Secret Source

  Scenario: 1Password returns only opaque SecretRef descriptors with zero plaintext secret values
    When "alice" lists items from 1Password vault "engineering"
    Then only opaque SecretRef descriptors are returned with zero plaintext secret fields

  Scenario: 1Password registers Vault settings contributor and connector descriptor
    When "alice" inspects 1Password settings and connector metadata
    Then 1Password contributes to Settings section "Vault" with brand "assets/icons/brands/1password.png"
