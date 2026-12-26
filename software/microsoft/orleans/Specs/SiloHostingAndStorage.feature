Feature: Orleans silo hosting and typed options binding
  OrleansSoftware binds IntoChatOS:Software:microsoft:orleans into validated OrleansOptions and declares its neuron types.

  Scenario: Package descriptor exposes canonical id and neuron types
    Given the Orleans software package descriptor
    Then the package id is "microsoft/orleans"
    And the descriptor declares neuron types including "ClusterHealth" and "ActivationTimer"

  Scenario: Typed options bind from IntoChatOS:Software:microsoft:orleans
    Given Orleans configuration with ClusterId "prod-cluster" and SiloPort 12345
    When OrleansOptions are bound and validated
    Then the bound ClusterId is "prod-cluster" and SiloPort is 12345
    And options validation succeeds

  Scenario: Invalid silo port fails options validation
    Given Orleans configuration with ClusterId "prod-cluster" and SiloPort 70000
    When OrleansOptions are bound and validated
    Then options validation fails
