Feature: Ino Infrastructure Provisioning
  Ino creates Postgres databases when Docker is available and falls back to local SQLite otherwise.

  Background:
    Given a clean DigitalBrain TestOS
    And Default Ino behaviors are active

  Scenario: Create Postgres database when Docker is available without Aspire
    Given Docker is available on this machine
    When user posts "/experience infra create postgres database invoices" in conversation "main"
    Then conversation "main" has an assistant reply containing "Created Postgres database `invoices`"

  Scenario: Fall back to local SQLite when Docker is not available
    Given Docker is not available on this machine
    When user posts "/experience infra create database invoices" in conversation "main"
    Then conversation "main" has an assistant reply containing "Created Sqlite database `invoices`"
