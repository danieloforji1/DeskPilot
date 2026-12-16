# DeskPilot × P6 agent mode

Feature-flagged Primavera P6 Professional / Excel specialist mode that uses a
[p6-agent-vault](https://github.com/danieloforji1/p6-agent-vault) clone as the
knowledge substrate and a local SQLite memory database for experiential learning.

**Default:** off. Upstream DeskPilot behavior is unchanged until you enable it.

## Quick start (Windows)

Full steps: **[WINDOWS.md](./WINDOWS.md)** (build, publish, settings, UI).

```bat
dotnet build DeskPilot.sln -c Release
```

Enable `p6Agent.enabled` (Settings → Advanced, or `settings.json`). Point `vaultPath` at a
p6-agent-vault clone. Prefer dry-run + staging schedules for first runs.

## Status matrix

See **[status-matrix.md](./status-matrix.md)** for implemented / untested / proposed.

| Capability | Status |
|------------|--------|
| Experience recording, SQLite+FTS, retrieval, outcome classification | **Implemented** |
| Vault prompt overlay + scoped mutation gate | **Implemented** |
| Skill Registry + deterministic Skill Runner | **Implemented** |
| Auto/Discovery/Skill/Turbo modes + UI | **Implemented** |
| Skill Compiler + correction hooks | **Implemented** |
| Teach Mode (tools + WPF) | **Implemented** (flagged; not soak-tested on P6) |
| P6 Intelligence hub (Skills/Memory/Performance/Video) | **Implemented** (flagged panels) |
| Video local ingest + optional-deps pipeline | **Implemented** (no remote download; no auto-verify) |
| P6/Excel candidate staging skill library | **Implemented** (candidate only) |
| Verified production P6 UI / measured turbo demos | **Not claimed** |

## Feature flags (`p6Agent`)

| Flag | Default | Purpose |
|------|---------|---------|
| `enabled` | false | Master switch |
| `executionMode` | `auto` | `auto` \| `discovery` \| `skill` \| `turbo` |
| `autoExecuteRoutedSkills` | true | Turbo may run verified skills without an LLM turn |
| `skillRunnerEnabled` | true | `skill_*` tools |
| `teachModeEnabled` | false | Teach UI/tools |
| `videoLearningEnabled` | false | Video ingest/pipeline |
| `performanceUiEnabled` | false | Measured performance panel |
| `allowStagingSkillOps` | false | Allow `untested_desktop` ops in `skill_run` |

## Tests

```bat
dotnet test tests\DeskPilot.Linux.Tests --filter FullyQualifiedName~P6
dotnet test tests\DeskPilot.Tests --filter FullyQualifiedName~P6
```

## Docs

- [WINDOWS.md](./WINDOWS.md) — build / install / enable
- [status-matrix.md](./status-matrix.md) — honest capability matrix
- [architecture.md](./architecture.md) — runtime hooks
- [skill-runner.md](./skill-runner.md) — deterministic execution
- [learning.md](./learning.md) — compiler / teach / video
- [skill-op-map.md](./skill-op-map.md) — ops → tools
- [audit.md](./audit.md) — source audit
