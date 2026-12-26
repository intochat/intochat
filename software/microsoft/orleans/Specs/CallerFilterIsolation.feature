Feature: Orleans caller filter isolation and request context propagation
  OrleansRequestContextStore isolates ambient caller context per async flow.

  Scenario: Ambient context round-trips through OrleansRequestContextStore
    Given an empty OrleansRequestContextStore
    When I set ambient key "caller.brain" to "brain-alpha"
    Then reading ambient key "caller.brain" returns "brain-alpha"
    When I clear ambient key "caller.brain"
    Then reading ambient key "caller.brain" returns null
