Feature: Mesh peer trust and revocation epochs
  MeshDirectory enforces HTTPS peer endpoints and rejects stale-epoch delta envelopes.

  Scenario: Registering and revoking a peer increments the revocation epoch
    Given a MeshDirectory neuron for brain "brain-mesh"
    When the owner registers peer "laptop-1" at "https://10.0.0.2:7443"
    Then mesh status lists peer "laptop-1" at revocation epoch 0
    When the owner revokes peer "laptop-1"
    Then mesh status excludes "laptop-1" and revocation epoch is 1

  Scenario: Delta envelopes from a revoked epoch are rejected
    Given a MeshDirectory neuron for brain "brain-mesh"
    And the owner bumps the revocation epoch
    When a delta envelope with sequence 1 and epoch 0 is replicated
    Then the replication report records 1 stale-epoch rejection

  Scenario: Mesh Devices displays storage, GPU tok/s, Friends on Mesh, and Pair Device QR modal
    Given a MeshDirectory neuron for brain "brain-mesh"
    When the owner opens "app.mesh" and clicks "+ Pair Device"
    Then "modal:pair-device-qr" opens with an encrypted pairing payload
