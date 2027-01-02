# Recorded samples for the facts

Nothing here was measured on the cluster.

- `bench-runs.jsonl` and `bench-summary.md`: a part of a run of `eng/spark/bench/bench.cs` through the gateway against a fake engine on loopback, with one failed request, one contended cell and one tool call that does not parse. The speeds are those of the fake.
- `vllm-metrics.txt`: written by hand in the format of vLLM's metrics page, with the metric names from its documentation. Replace it with a page from the head node when one has been recorded.
