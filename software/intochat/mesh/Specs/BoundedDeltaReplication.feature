Feature: Bounded delta replication in MeshDirectory
  MeshDirectory caps retained delta envelopes to MaxRetainedDeltas while preserving the LastReplicatedSequence watermark.

  Scenario: Retaining deltas beyond MaxRetainedDeltas evicts oldest entries and keeps watermark
    Given a MeshDirectory neuron with MaxRetainedDeltas 16
    When 24 sequential delta envelopes are appended
    Then PullDeltas from 0 returns 16 envelopes starting at sequence 9
    And mesh status LastReplicatedSequence is 24
