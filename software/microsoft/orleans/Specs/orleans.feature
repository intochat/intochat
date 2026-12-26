Feature: Orleans Software Package
  Scenario: Orleans package descriptor is valid
    Given the Orleans software package descriptor
    Then the package id is "microsoft/orleans"
