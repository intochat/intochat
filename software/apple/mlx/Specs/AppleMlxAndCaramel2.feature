Feature: Apple Silicon MLX accelerator and Caramel-2 48 kHz studio voice
  As a macOS Apple Silicon user with at least 16 GB Unified Memory
  I want zero-Python mlx-c inference and Caramel-2 48 kHz streaming TTS
  And graceful fallback to CPU ONNX Kokoro-82M on non-Apple hosts

  Scenario: Apple Silicon Mac with 24 GB Unified Memory gets priority 100, normalizes model prefixes, retries timeouts, and streams 48 kHz Caramel-2 WAV audio
    Given an AppleMlxClientFactory and Caramel2MlxTtsSynthesizer on an Apple Silicon Mac with 24 GB unified memory
    When I probe Apple MLX and synthesize "Welcome to IntoChat Studio" with Caramel-2
    Then the Apple MLX effective priority is 100
    And probing Apple MLX delegates to the transport and reports healthy status
    And Apple MLX enforces Supports capability and model checks
    And Apple MLX chat clients strip "mlx/" and "apple-mlx/" prefixes, propagate metadata, and retry a single TimeoutException
    And the Caramel-2 streaming response emits valid 48000 Hz WAV audio chunks

  Scenario: Non-Apple host skips transport probing and gracefully marks Apple MLX unavailable
    Given an AppleMlxClientFactory on a Windows x64 host
    When I probe Apple MLX on the non-Apple host
    Then the Apple MLX effective priority is 0
    And probing Apple MLX skips the transport probe and reports unavailable
