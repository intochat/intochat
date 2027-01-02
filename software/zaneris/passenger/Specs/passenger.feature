Feature: Passenger IDE for agents
  As an agent working on someone's code
  I want Passenger's own tools, running over the folder they chose
  So that my answers come from their real code and they never install anything by hand

  Background:
    Given "alice" has a solution "shop" with class "Invoice" in "Billing/Invoice.cs"
    And "alice" has a solution "blog" with class "Post" in "Posts/Post.cs"
    And IntoChat is set to work in "shop"

  Scenario: The first request installs Passenger and answers from the configured solution
    When the agent of "alice" looks for class "Invoice"
    Then the agent is told "Billing/Invoice.cs"
    And Passenger was downloaded 1 time and started 1 time

  Scenario: Requests that arrive together share one download and one running Passenger
    When 5 agents of "alice" look for class "Invoice" at the same time
    Then every agent is told "Billing/Invoice.cs"
    And Passenger was downloaded 1 time and started 1 time

  Scenario: Agents are offered Passenger's own tools, unchanged
    When the agent of "alice" asks which tools there are
    Then the agent is offered exactly:
      | Tool        | Only reads | Requires |
      | find_symbol | yes        | query    |
      | rename      | no         | to       |

  Scenario: A tool that fails tells the agent why
    When the agent of "alice" looks for class "Ghost"
    Then the agent gets the error "No class named 'Ghost'"

  Scenario: The folder someone opens is still open after IntoChat unloads Passenger's neuron
    Given "alice" opened "blog"
    When Passenger's neuron is unloaded
    And the agent of "alice" looks for class "Post"
    Then the agent is told "Posts/Post.cs"

  Scenario: Passenger restarts only when the folder changes
    Given "alice" opened "blog"
    When "alice" opens "blog"
    Then Passenger was downloaded 1 time and started 1 time
    When "alice" opens "shop"
    Then Passenger was downloaded 1 time and started 2 times

  Scenario: A Passenger that stopped is started again for the next request
    Given the agent of "alice" looked for class "Invoice"
    And Passenger of "alice" stopped
    When the agent of "alice" looks for class "Invoice"
    Then the agent is told "Billing/Invoice.cs"
    And Passenger was downloaded 1 time and started 2 times

  Scenario: One person's folder never changes another's
    Given "alice" opened "blog"
    When the agent of "bob" looks for class "Invoice"
    Then the agent is told "Billing/Invoice.cs"
    When the agent of "alice" looks for class "Post"
    Then the agent is told "Posts/Post.cs"

  Scenario: Opening a folder that does not exist is refused and the open folder stays
    Given "alice" opened "blog"
    When "alice" opens "deleted"
    Then it is refused because "does not exist"
    When the agent of "alice" looks for class "Post"
    Then the agent is told "Posts/Post.cs"

  Scenario: Without a folder to work in, the agent learns which setting to fill and nothing is downloaded
    Given IntoChat has no folder to work in
    When the agent of "alice" looks for class "Invoice"
    Then it is refused because "IntoChatOS:Software:zaneris:passenger:DefaultWorkspaceRoot"
    And Passenger was downloaded 0 times and started 0 times

  Scenario: A download that was tampered with never runs, and the next request fetches a good one
    Given the next download was tampered with
    When the agent of "alice" looks for class "Invoice"
    Then it is refused because "does not match its published hash"
    And Passenger was downloaded 1 time and started 0 times
    When the agent of "alice" looks for class "Invoice"
    Then the agent is told "Billing/Invoice.cs"
    And Passenger was downloaded 2 times and started 1 time
