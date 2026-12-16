# Windows build, install, and enable P6 agent

## Build (developer machine)

Requires .NET 10 SDK and Windows (WPF).

```bat
git clone https://github.com/danieloforji1/DeskPilot
cd DeskPilot
git checkout cursor/p6-agent-intelligence-2a06

dotnet build DeskPilot.sln -c Release
```

Self-contained single-file publish:

```bat
dotnet publish src\DeskPilot\DeskPilot.csproj -c Release -r win-x64
```

Output: `bin\publish\` (see project `PublishDir`).

## Install

1. Copy the published exe (or run from `bin\Release\net10.0-windows\`).
2. First launch creates `%AppData%\DeskPilot\settings.json` (or portable `DeskPilotData\`).
3. Optional: clone the vault:

```bat
git clone https://github.com/danieloforji1/p6-agent-vault C:\vaults\p6-agent-vault
cd C:\vaults\p6-agent-vault
git checkout cursor/p6-vault-v2-intelligence-ad37
```

## Enable P6 agent

**UI:** Settings → enable **Advanced mode** (Interface) → **Advanced** → **P6 agent (experimental)**.

Or edit `settings.json`:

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
    "skillRunnerEnabled": true,
    "executionMode": "auto",
    "autoExecuteRoutedSkills": true,
    "teachModeEnabled": true,
    "videoLearningEnabled": true,
    "performanceUiEnabled": true,
    "allowStagingSkillOps": false,
    "defaultApplication": "P6_Professional"
  },
  "safety": {
    "confirm": "riskyOnly",
    "dryRun": true
  }
}
```

Restart DeskPilot after saving.

### UI surfaces (when `enabled`)

| Control | Where |
|---------|--------|
| Mode combo (auto/discovery/skill/turbo) | Main window top bar |
| Effective mode banner | Status events + mode label |
| P6 Intelligence hub | Skills / Teach / Memory / Performance / Video |
| Teach Mode window | Hub or toolbar (needs `teachModeEnabled`) |

### First runs

- Keep `safety.dryRun: true` and use staging schedules.
- Leave `allowStagingSkillOps: false` until you intentionally test candidate P6 skills.
- Turbo auto-executes **verified** generic desktop skills only (e.g. list windows) when inputs are ready — never unverified P6 candidates.

## Tests on Windows

```bat
dotnet test tests\DeskPilot.Tests\DeskPilot.Tests.csproj --filter FullyQualifiedName~P6
dotnet test tests\DeskPilot.Linux.Tests\DeskPilot.Linux.Tests.csproj --filter FullyQualifiedName~P6
```

(Linux.Tests also builds on Windows for core logic.)
