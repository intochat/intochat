Feature: ArtCraft Studio Suite — Real 3-Tier Execution & StorageRef Artifacts (artcraft/suite)

  Scenario: GridCraft evaluates real formulas and Sculta generates binary glTF 2.0 (.glb) into IStorageMounts
    Given "alice" boots ArtCraftSuiteSoftware with workspace storage
    When "alice" invokes "sheet.recalculate" on "gridcraft" for "storage://local/budget.csv"
    Then the output StorageRef contains computed formula totals and emits StudioDocumentUpdated
    When "alice" invokes "sculta.generateGlb" on "sculta" for "storage://local/box.glb"
    Then the output StorageRef starts with binary glTF 2.0 magic bytes 0x46546C67
