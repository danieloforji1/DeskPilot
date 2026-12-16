# Implemented vs untested vs proposed

| Capability | Status | Evidence |
|------------|--------|----------|
| Experience recording + sanitization | **Implemented** | Unit tests; wired via `RecordingToolHost` |
| SQLite + FTS memory + retrieval | **Implemented** | Linux P6 tests |
| Outcome classification (uncertain ≠ success) | **Implemented** | Unit tests |
| Vault prompt overlay | **Implemented** | Locator + runtime overlay |
| Scoped mutation gate | **Implemented** | Unit tests |
| Skill Registry + JSON persistence | **Implemented** | Seeds builtins + P6 staging library |
| Deterministic Skill Runner (no LLM between ops) | **Implemented** | Linux runner tests |
| Task routing (alias/phrase/keywords) | **Implemented** | Unit tests |
| Auto / Discovery / Skill / Turbo modes | **Implemented** | `ModeSelector` + UI combo + status; Turbo auto-exec for verified |
| Skill Compiler (candidates, no `allows_bulk`) | **Implemented** | `P6LearningTests` |
| User-correction hooks | **Implemented** | `memory_record_correction` + recorder |
| Teach Mode capture → candidate | **Implemented** | User hooks (Windows mouse/keyboard + UIA) + agent tools + WPF; **untested** soak on live P6 |
| WPF Skills / Teach / Memory / Performance / Video hub | **Implemented** | `P6HubWindow` (Windows only) |
| Performance panel | **Implemented** | Measured samples or empty — never fake |
| Video local ingest + modular pipeline | **Implemented** | Hash/ingest/stages; FFmpeg/Whisper optional skip; candidate stub |
| P6/Excel staging skill library | **Implemented** | Candidate seeds; **not verified** on real apps |
| Verified production P6 selectors | **Proposed / untested** | Requires real P6 Professional machine |
| Full Whisper/FFmpeg extraction auto-run | **Proposed** | Tools probed; not auto-invoked |
| Execution optimizer / composition loops | **Proposed** | Not in this PR |
| Measured turbo P6 rename acceptance demo | **Untested** | Needs real P6 + instrumentation |

See also [WINDOWS.md](./WINDOWS.md), [learning.md](./learning.md), [skill-runner.md](./skill-runner.md).
