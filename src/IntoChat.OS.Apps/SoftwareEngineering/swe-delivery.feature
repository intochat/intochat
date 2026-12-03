Feature: Software Engineering Parallel Delivery & Adversarial Review Loop
  @scrum-master schedules unblocked stories with zero OwnedPaths overlap across parallel worker
  lanes while holding dependent or overlapping stories in Todo, and @developer executes an
  isolated worktree Build -> Review -> Fix loop capped at 3 rounds.

  Background:
    Given a clean DigitalBrain TestOS
    And the "into-chat/software-engineering" Experience Pack is installed

  Scenario: Zero-overlap parallel WIP scheduler dispatches unblocked disjoint stories and holds dependents
    Given refined backend API and web frontend stories have disjoint OwnedPaths and zero blockers
    And a verification story depends on both backend API and web frontend stories
    When @scrum-master evaluates the milestone queue
    Then backend API and web frontend are dispatched in parallel on WorkerSlot 1 and WorkerSlot 2
    And the verification story remains held in Todo until both upstream stories open StoryPrOpened
    And stories with overlapping OwnedPaths are never dispatched simultaneously

  Scenario: Developer iterates up to 3 Build-Review-Fix rounds and transitions failing stories to Blocked
    Given a story is dispatched to a parallel developer worker lane
    When Round 1 review reports a "[BLOCKING]" finding and Round 2 fixes it cleanly
    Then IDiffControl records ReviewRound 2 with Verdict Passed and StoryPrOpened is published
    When another story fails verification across all 3 rounds
    Then ILinearIssue transitions cleanly to "Blocked" after Round 3 without looping further
