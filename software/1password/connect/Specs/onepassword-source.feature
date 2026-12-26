Feature: 1Password Connect — Zero-Plaintext External Secret Source

  Scenario: 1Password returns only opaque SecretRef descriptors with zero plaintext secret values
    When "alice" lists items from 1Password vault "engineering"
    Then only opaque SecretRef descriptors are returned with zero plaintext secret fields
