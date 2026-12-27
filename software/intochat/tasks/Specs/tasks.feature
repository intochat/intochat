Feature: Persistent Workspace Task Board (intochat/tasks)

  Scenario: Task lifecycle, PersonOnly ask/answer gate, StorageRef artifacts, and deactivation durability
    When "alice" creates task "Ship Wave 1" and transitions it to InProgress
    And agent "ino" posts an AskPrompt "Deploy to staging?" with options "Yes, No"
    And agent "ino" attempts to call AnswerAskAsync directly
    Then AnswerAskAsync is rejected as PersonOnly
    When "alice" answers "Yes", attaches StorageRef "storage://local/logs/build.txt", and the TaskLedger neuron deactivates and reactivates
    Then task "Ship Wave 1" retains answer "Yes" and its StorageRef artifact

  Scenario: Tasks creates a task, switches to Kanban, opens Detail Drawer, and delegates to Assistant
    When the owner adds task "Verify UI v5" with tag "UI v5", switches to "kanban", opens its drawer, and clicks "Delegate to Assistant"
    Then IOrchestrator receives a work item for "Verify UI v5"
