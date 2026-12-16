# Bloqz Pilot × P6 agent mode

Primavera P6 Professional / Excel specialist mode that uses a
[p6-agent-vault](https://github.com/danieloforji1/p6-agent-vault) clone as the
knowledge substrate and a local SQLite memory database for experiential learning.

**Default:** **on** in Bloqz Pilot. `autoApproveMutations` is **on** (Act without asking —
no scoped permission waits). Staging skill ops stay **off**. SafetyGuard, stop hotkey,
and failsafe corner stay active. Turn Act without asking off (or enable scoped approval)
in Settings → **P6 agent** to restore permission waits. Turn the master switch off for
plain computer-use only.

## Quick start (Windows)

Full steps: **[WINDOWS.md](./WINDOWS.md)** (build, publish, first run).

```bat
dotnet build DeskPilot.sln -c Release
```

On first launch, P6 is already enabled. Clone the vault (or set `BLOQZ_P6_VAULT`) if
auto-discovery does not find it. Prefer Dry run + staging schedules for first live
mutations. Open P6 / Excel when the task needs them.

## Status matrix

See **[status-matrix.md](./status-matrix.md)** for implemented / untested / proposed.

| Capability | Status |
|------------|--------|
| Experience recording, SQLite+FTS, retrieval, outcome classification | **Implemented** |
| Vault prompt overlay + scoped mutation gate | **Implemented** |
| Skill Registry + deterministic Skill Runner | **Implemented** |
| Auto/Discovery/Skill/Turbo modes + UI | **Implemented** |
| Skill Compiler + correction hooks | **Implemented** |
| Teach Mode (user capture + tools + WPF) | **Implemented** (on by default; Windows hooks; not soak-tested on P6) |
| P6 Intelligence hub (Skills/Memory/Performance/Video) | **Implemented** |
| Video local ingest + optional-deps pipeline | **Implemented** (no remote download; no auto-verify) |
| P6/Excel candidate staging skill library | **Implemented** (candidate only; staging ops off by default) |
| Verified production P6 UI / measured turbo demos | **Not claimed** |

## Feature flags (`p6Agent`)

| Flag | Default | Purpose |
|------|---------|---------|
| `enabled` | **true** | Master switch |
| `autoApproveMutations` | **true** | Act without asking — skip scoped mutation prompts |
| `autoCloneVault` | **true** | Clone/seed Bloqz vault when local path missing |
| `executionMode` | `auto` | `auto` \| `discovery` \| `skill` \| `turbo` |
| `autoExecuteRoutedSkills` | true | Turbo may run verified skills without an LLM turn |
| `skillRunnerEnabled` | true | `skill_*` tools |
| `useVaultSystemPrompt` | true | Overlay vault `AGENT_SYSTEM_PROMPT.md` |
| `teachModeEnabled` | **true** | Teach UI/tools |
| `teachUserCaptureEnabled` | **true** | Record user mouse/keyboard on authorized apps (Windows hooks + UIA) |
| `teachAiRefineEnabled` | **true** (always on in UI) | Finish always LLM-refines Teach candidates for reusable `{{inputs}}` (steps only, not video; API/Ollama) |
| `videoLearningEnabled` | **true** | Video ingest/pipeline |
| `performanceUiEnabled` | **true** | Measured performance panel |
| `requireScopedApprovalForMutations` | false when auto-approve on | High-impact edits need approval when auto-approve is off |
| `allowStagingSkillOps` | **false** | Allow `untested_desktop` ops in `skill_run` |

Vault: Settings → P6 agent, env `BLOQZ_P6_VAULT` / `P6_AGENT_VAULT`, or auto-clone of
https://github.com/danieloforji1/p6-agent-vault. Runtime skills work without a full vault.

## Tests

```bat
dotnet test tests\DeskPilot.Linux.Tests --filter FullyQualifiedName~P6
dotnet test tests\DeskPilot.Tests --filter FullyQualifiedName~P6
```

## Docs

- [WINDOWS.md](./WINDOWS.md) — build / install / first run
- [status-matrix.md](./status-matrix.md) — honest capability matrix
- [architecture.md](./architecture.md) — runtime hooks
- [skill-runner.md](./skill-runner.md) — deterministic execution
- [learning.md](./learning.md) — compiler / teach / video
- [skill-op-map.md](./skill-op-map.md) — ops → tools
- [audit.md](./audit.md) — source audit
