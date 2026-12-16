# DeskPilot × P6 agent mode

Feature-flagged Primavera P6 Professional / Excel specialist mode that uses a
[p6-agent-vault](https://github.com/danieloforji1/p6-agent-vault) clone as the
knowledge substrate and a local SQLite memory database for experiential learning.

**Default:** off. Upstream DeskPilot behavior is unchanged until you enable it.

## Enable on Windows

1. Clone or pull `p6-agent-vault` (prefer the V2 branch when available):

   ```bat
   git clone https://github.com/danieloforji1/p6-agent-vault C:\vaults\p6-agent-vault
   cd C:\vaults\p6-agent-vault
   git fetch origin
   git checkout cursor/p6-vault-v2-intelligence-ad37
   ```

2. Build DeskPilot (from this fork):

   ```bat
   dotnet build DeskPilot.sln -c Release
   ```

3. Edit `%AppData%\DeskPilot\settings.json` (or portable `DeskPilotData\settings.json`) and set:

   ```json
   {
     "vault": {
       "path": "C:\\vaults\\p6-agent-vault",
       "enabled": true,
       "allowWrites": false
     },
     "p6Agent": {
       "enabled": true,
       "vaultPath": "C:\\vaults\\p6-agent-vault",
       "useVaultSystemPrompt": true,
       "retrieveMemoryBeforeTask": true,
       "recordExperiences": true,
       "requireScopedApprovalForMutations": true,
       "maxMemoryHits": 5,
       "memoryDbPath": "",
       "defaultApplication": "P6_Professional",
       "skillRunnerEnabled": true,
       "teachModeEnabled": false,
       "videoLearningEnabled": false,
       "performanceUiEnabled": false,
       "allowStagingSkillOps": false
     },
     "safety": {
       "confirm": "riskyOnly",
       "dryRun": true
     }
   }
   ```

4. Restart DeskPilot. Memory DB defaults to
   `%LocalAppData%\DeskPilot\p6-memory.db`.

5. For first runs, keep `safety.dryRun: true` and use staging/synthetic schedules
   only. Production mutations still require scoped approval when
   `requireScopedApprovalForMutations` is true.

## What this slice implements

| Capability | Status |
|------------|--------|
| Experience recording on session/tool events | **Implemented** (mode/skill/interventions; sanitized) |
| SQLite + FTS memory with schema versioning | **Implemented** |
| Memory retrieval before task execution | **Implemented** (deterministic filters + FTS) |
| Outcome classification | **Implemented** (`verified_success` never without independent evidence; uncertain ≠ success) |
| Vault path + `AGENT_SYSTEM_PROMPT.md` overlay | **Implemented** |
| High-impact mutation gate (scoped approval) | **Implemented** at tool boundary |
| Skill Registry (persistent `*.skill.json`) | **Implemented** |
| Deterministic Skill Runner via guarded `IToolHost` | **Implemented** — no LLM between ops |
| `skill_list` / `skill_plan` / `skill_run` / `skill_route` tools | **Implemented** (when `p6Agent.enabled`) |
| Basic task routing (alias / keywords) | **Implemented** |
| Generic desktop primitive skills | **Implemented** (list/focus/wait/observe) |
| Skill Compiler (`skill_compile`) | **Implemented** — candidates only; never `allows_bulk` |
| User-correction memory (`memory_record_correction`) | **Implemented** |
| Teach Mode (tools + WPF window) | **Implemented** behind `teachModeEnabled` — UIA-first via tool feed; **not** soak-tested on P6 |
| Video Learning | **Scaffold only** behind `videoLearningEnabled` (register/list; no download/transcribe) |
| Performance summary | **Scaffold** behind `performanceUiEnabled` (measured samples only) |
| Full P6 playbook library (verified) | **Not claimed** — staging only |
| Verified production P6 UI selectors | **Not claimed** — staging/`untested_desktop` only |

## Staging tests

```bat
dotnet test tests\DeskPilot.Tests\DeskPilot.Tests.csproj --filter FullyQualifiedName~P6
```

On Linux CI / cores:

```bash
dotnet test tests/DeskPilot.Linux.Tests/DeskPilot.Linux.Tests.csproj --filter FullyQualifiedName~P6
```

## Docs in this folder

- [Source audit](./audit.md) — DeskPilot capabilities verified from code
- [Architecture](./architecture.md) — runtime hooks and data flow
- [Skill Runner](./skill-runner.md) — deterministic execution
- [Learning / Teach / Video](./learning.md) — compiler, corrections, scaffolds (honest status)
- [Skill mapping](./skill-op-map.md) — declarative ops → tools
