Feature: Iroh QUIC Mesh Transport, OpenMLS & Automatic Fallback Ladder

  Scenario: Two peers behind simulated NAT exchange encrypted BrainEnvelope via Iroh NodeId
    Given Peer A and Peer B start intochat_net nodes with Ed25519 identities
    When Peer A sends a signed BrainEnvelope to Peer B by NodeId
    Then Peer B verifies the PeerCapabilityGrant and receives the envelope without any public IP
    And telemetry records intochat.mesh.connection_path and intochat.mesh.quic_rtt_ms

  Scenario: OpenMLS RFC 9420 group encrypts messages and exports matching epoch secrets with BLAKE3 blob transfer
    Given Peer A and Peer B start intochat_net nodes with Ed25519 identities
    When Peer A and Peer B establish an OpenMLS group and transfer a BLAKE3 blob
    Then both peers decrypt the E2EE message, export identical 32-byte secrets, and verify the blob bytes
