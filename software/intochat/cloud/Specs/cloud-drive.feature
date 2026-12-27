Feature: IntoChat Cloud Drive (IStorage) & Multi-Service Integration Broker

  Scenario: CloudDriveStorage writes content to storage://cloud/ with a ShardCid
    When "alice" writes "notes/spec.md" to CloudDriveStorage
    Then StorageRef "notes/spec.md" is indexed with a ShardCid and storage.item.changed is emitted
    And CloudIntegrationBroker lists "github", "linear", "google-drive", "gmail", and "salesforce"

  Scenario: CloudSoftware contributes Files & Custody settings and ConnectorDescriptor
    Then CloudSoftware exposes Files settings contributor and connector id "intochat-cloud"
