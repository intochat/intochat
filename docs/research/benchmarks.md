# Empirical Benchmarks & Live Hardware Proofs

- **Related:** [docs/general-intelligence.md](../general-intelligence.md) · [general-intelligence-math.md](general-intelligence-math.md)

---

## 1. Local GPU Cognitive Gym & Transfer Benchmarks

Measured on local consumer hardware using **`Qwen2.5-Coder-14B`**, **`embeddinggemma`**, and isolated Docker devcontainer compartments:

| Benchmark Gate | Cold Baseline (No Skill) | With IntoChat GI & `.intochatskill` | Measured Gain |
| :--- | :---: | :---: | :--- |
| **Local Training (50 C# + 30 Image Tasks)** | `5.3%` `Pass@1` (`435.8` tokens/task) | **`100.0%` `Pass@1`** (`0.0` LLM tokens on learned flows) | **`+94.7 pp` accuracy**, `< 0.01 ms` routing, `0 / 32` false triggers |
| **Cold-Brain Zero-Shot Transfer (Brain A → Cold Brain B)** | `16.7%` Turn-1 `Pass@1` | **`100.0%` (`12 / 12`) Turn-1 `Pass@1`** after installing `codebase-guardian` (`155.2 KiB`) | **`0.55 ms` decision time**, `5 / 5` C# anti-patterns caught, `0` residue on uninstall |
| **1-Turn Rule Replacement (`-1.0f` Inhibition)** | Repeats deprecated tool/rule | **`10 / 10` (`100%`)** immediate switch on Turn 1 | Instant 1-turn adaptation without erasing audit history |

---

## 2. Runtime & Isolation Proofs

- **Rolling Kernel Upgrade (`os-b → os-a`):** `600 / 600` concurrent `/mcp` calls succeeded with `0` dropped requests during live rolling kernel replacement.
- **Secret Custody (`pin-vault`):** Human TTY `stdin` → `mlock()` RAM custody verified with `0` MCP tool secret reads and `0` `.env` / `/proc` leaks.
- **Native AOT & Sovereign Boot:** `PublishAot=true` exit `0`, `13 / 13` KVM + Secure Boot + `EROFS` OS image verification checks passed.
