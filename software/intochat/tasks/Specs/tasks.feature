Feature: Persistent Workspace Task Board (intochat/tasks)

  Scenario: Task lifecycle, PersonOnly ask/answer gate, StorageRef artifacts, and deactivation durability
    When "alice" creates task "Ship Wave 1" and transitions it to InProgress
    And agent "ino" posts an AskPrompt "Deploy to staging?" with options "Yes, No"
    And agent "ino" attempts to call AnswerAskAsync directly
    Then AnswerAskAsync is rejected as PersonOnly
    When "alice" answers "Yes", attaches StorageRef "storage://local/logs/build.txt", and the TaskLedger neuron deactivates and reactivates
    Then task "Ship Wave 1" retains answer "Yes" and its StorageRef artifact
