Feature: PostgreSQL Provider for Orleans Storage & ISqlDatabase (postgres/postgres)

  Scenario: PostgresModuleOptions derives deterministic database names and PostgresSoftware registers cleanly
    When PostgresModuleOptions derives a database name for "My-App 01"
    Then the derived database name is "intochat_my_app_01"
    And PostgresSoftware has package id "postgres/postgres"
