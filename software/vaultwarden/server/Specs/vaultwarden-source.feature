Feature: Vaultwarden Server — Zero-Plaintext External Secret Source

  Scenario: Vaultwarden returns only opaque SecretRef descriptors
    When "alice" lists items from Vaultwarden org "personal"
    Then Vaultwarden returns opaque SecretRef descriptors only
