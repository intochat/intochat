Feature: Semantic Tool Context Provider and Token Reduction
  Scenario: Semantic CapabilityBelt selects ArtCraft tools out of 40 registered MCP tools
    Given 40 registered MCP tools including "artcraft_execute", "artcraft_save", and "window_open"
    When the user asks "Open Book1.xlsx and sum column B"
    Then SemanticToolContextProvider returns at most 12 tools including "window_open", "artcraft_execute", and "artcraft_save"
    And estimated tool schema tokens are reduced by at least 70 percent
