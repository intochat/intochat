Feature: In-Process ONNX Perception on CPU with 0 MB GPU VRAM
  Scenario: ArcticEmbedOnnxProvider produces 256-D Matryoshka vectors on CPU with zero GPU VRAM
    Given an in-process ArcticEmbedOnnxProvider configured for CPU execution
    When embedding a spreadsheet query and candidate tool descriptions at 256 dimensions
    Then each vector has length 256 with unit norm, 0 MB GPU VRAM allocated, and ArtCraft spreadsheet tools rank highest

  Scenario: Voice barge-in cancels active TTS synthesis immediately
    Given an active CascadedTalkPipeline streaming Kokoro-82M audio
    When Silero VAD detects new user speech
    Then the active TTS stream is cancelled within 50ms and STT begins capturing the new utterance
