Feature: Local Runtime Context Floor & Reasoning Stream Sanitizer
  Scenario: Ollama requests with 30 tools never fall below 16384 num_ctx
    Given a local Ollama chat client wrapped in OllamaContextFloorChatClient
    When a turn with 30 MCP tools is dispatched
    Then the outbound ChatOptions.AdditionalProperties["num_ctx"] is at least 16384

  Scenario: Split-token <think> tags never leak into visible text or TTS
    Given a streaming response emitting chunks "<th", "ink>secret plan</th", "ink>Hello user!"
    When processed by ReasoningStreamSanitizerChatClient
    Then visible TextContent concatenates to exactly "Hello user!"
    And TextReasoningContent concatenates to "secret plan"

  Scenario: Unclosed <think> tag stays quarantined as reasoning
    Given a streaming response emitting "<think>partial reasoning without close"
    When processed by ReasoningStreamSanitizerChatClient
    Then visible TextContent is empty and TextReasoningContent contains "partial reasoning without close"

  Scenario: Guarded pipeline retries transient errors, emits OTLP metrics, delegates llama-server args, and splits local defaults
    Given a guarded chat client built with BuildGuardedChatClient over a flaky provider
    When a streaming turn succeeds after one transient HttpRequestException
    Then the visible reply is "Recovered reply" with zero leaked reasoning tags
    And telemetry counters for context floor, reasoning tags stripped, and gen_ai duration are recorded
    And llama-server launch arguments include flash attention, q8_0 KV cache, and context >= 16384
    And StructuredJsonClassifier deserializes via TryGetTypeInfo and LocalSelfHosted splits Fast, Chat, and Think
