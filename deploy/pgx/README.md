# IntoChat Dual Lenovo ThinkStation PGX (DGX Spark) Cluster

Private dual-node NVIDIA GB10 (`242 GiB` combined unified memory, `218 Gb/s` dual-rail QSFP112 ConnectX-7 RoCE v2) inference cluster backing IntoChat's `IntoChat Auto` router.

## Topology
- **`pgx-1` (`192.168.50.38`, RoCE `192.168.100.1` / `192.168.101.1`)**:
  - `:8000` Unified IntoChat OpenAI Gateway + `/cluster/health` (`gateway.py`)
  - `:8001` `vLLM TP=2` head (`deepseek-v4-flash`, 284B MoE NVFP4)
  - `:8002` `llama-server` (`muse-glimmer-1.5-uncensored`, 1M multimodal + uncensored)
- **`pgx-2` (`192.168.50.128`, RoCE `192.168.100.2` / `192.168.101.2`)**:
  - `vLLM TP=2` Ray worker over dual-rail RoCE v2
  - `:8998` `pgx-personaplex.service` (`nvidia/personaplex-7b-v1`, full-duplex voice-to-voice)
  - `:8003` `pgx-flux-shim.service` (`FLUX.1-schnell` on-demand via `stable-diffusion.cpp`, `0 GiB` idle)

## Connect from IntoChat
Configure in **Settings -> AI & Providers -> IntoChat Spark / Private Server URL**:
- Gateway: `http://192.168.50.38:8000/v1`
- PersonaPlex Voice-to-Voice (Perception `PersonaPlexEndpoint`): `http://192.168.50.128:8998`

## Enable Tailscale Mesh (Optional Remote Access)
Run once interactively on each node to authenticate Tailscale and switch URLs to the Tailscale MagicDNS/100.x IP:
```bash
sudo tailscale up
```
