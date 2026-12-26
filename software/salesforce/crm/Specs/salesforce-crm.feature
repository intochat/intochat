Feature: Salesforce CRM — SOQL Read-Only Guard & Opportunity Stage Signals

  Scenario: SalesforceCrm enforces SoqlReadOnlyGuard and emits CrmOpportunityStageChanged
    When "alice" runs read-only SOQL "SELECT Id FROM Opportunity" on Salesforce org "prod"
    Then Salesforce returns 1 record
    When "alice" runs mutating SOQL "DELETE FROM Opportunity" on Salesforce org "prod"
    Then SoqlReadOnlyGuard rejects the SOQL query
