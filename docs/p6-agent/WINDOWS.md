# Bloqz Pilot — Windows build, install, and first run

Product display name: **Bloqz Pilot**. The published exe remains `DeskPilot.exe` (assembly/project names unchanged for compatibility). Settings still live under `%APPDATA%\DeskPilot\`.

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

## First run (P6 ready by default)

1. Copy the published exe (or run from `bin\Release\net10.0-windows\`).
2. First launch creates `%AppData%\DeskPilot\settings.json` with **P6 agent already enabled**:
   - `p6Agent.enabled`, Teach / Video / Performance, Skill Runner, vault overlay, `executionMode: auto`
   - **Staging-safe:** `allowStagingSkillOps: false`, `requireScopedApprovalForMutations: true`
   - SafetyGuard, confirmation gates, stop hotkey / failsafe corner are unchanged
3. Point Bloqz Pilot at a vault (only if auto-discovery misses it):

```bat
git clone https://github.com/danieloforji1/p6-agent-vault C:\vaults\p6-agent-vault
```

**Vault discovery order** (first hit wins):

1. `p6Agent.vaultPath` in Settings → **P6 agent**
2. Notes `vault.path` if that folder looks like a P6 vault
3. Env: `BLOQZ_P6_VAULT`, `P6_AGENT_VAULT`, or `DESKPILOT_P6_VAULT`
4. Sibling / common folders: `p6-agent-vault` next to the exe or cwd, `~\vaults\p6-agent-vault`, `~\p6-agent-vault`, `C:\vaults\p6-agent-vault`

### What you still need

| Need | Why |
|------|-----|
| Model provider ready | Claude Code login (`claude auth login`) **or** an API key in Models & providers |
| Vault path (if not discovered) | Knowledge overlay + P6 prompts |
| Primavera P6 / Excel open when relevant | Desktop automation needs the real UI |
| Optional: turn on Dry run | Settings → Safety — useful for first live mutations |
| Optional: `allowStagingSkillOps` | Only when intentionally testing candidate P6 skills |

### UI

| Control | Where |
|---------|--------|
| P6 toggles / vault path | Settings → **P6 agent** (always visible; not under Advanced) |
| Mode combo (auto/discovery/skill/turbo) | Main window top bar |
| P6 Intelligence hub | Skills / Teach / Memory / Performance / Video |

Turbo may auto-execute **verified** generic desktop skills only — never unverified P6 candidates while staging ops stay off.

## Tests on Windows

```bat
dotnet test tests\DeskPilot.Tests\DeskPilot.Tests.csproj --filter FullyQualifiedName~P6
dotnet test tests\DeskPilot.Linux.Tests\DeskPilot.Linux.Tests.csproj --filter FullyQualifiedName~P6
```

(Linux.Tests also builds on Windows for core logic.)
