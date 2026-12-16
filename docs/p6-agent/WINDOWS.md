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

## Easy open (Desktop + Start menu)

The app already ships with an icon (`src\DeskPilot\Assets\DeskPilot.ico`). You do not need a new logo for shortcuts.

After publish, install for the current user (no admin):

```powershell
powershell -ExecutionPolicy Bypass -File packaging\windows\install.ps1
```

That copies `DeskPilot.exe` to `%LocalAppData%\Programs\Bloqz Pilot\` and creates **Bloqz Pilot** shortcuts on the Desktop and Start menu. Uninstall:

```powershell
powershell -ExecutionPolicy Bypass -File packaging\windows\uninstall.ps1
```

## First run (P6 ready by default)

1. Prefer the install script above, or run `bin\publish\DeskPilot.exe` directly.
2. First launch creates `%AppData%\DeskPilot\settings.json` with P6 **on**:
   - `p6Agent.enabled`, Teach / Video / Performance, Skill Runner, vault overlay, `executionMode: auto`
   - **`autoApproveMutations: true`** — Act without asking (no scoped permission waits). SafetyGuard, stop hotkey, and failsafe corner still apply. Turn off in Settings → **P6 agent** to require approvals again.
   - **Staging-safe:** `allowStagingSkillOps: false`
3. Vault knowledge defaults to [p6-agent-vault](https://github.com/danieloforji1/p6-agent-vault):
   - Discover local path / env / sibling folders
   - Else **auto-clone** (or write a minimal seed) under `%LocalAppData%\DeskPilot\p6-agent-vault` when `autoCloneVault` is on
   - Runtime skills still work if the vault is missing; knowledge overlay is optional once skills are seeded

### What you still need

| Need | Why |
|------|-----|
| Model provider ready | Claude Code login (`claude auth login`) **or** an API key in Models & providers |
| Primavera P6 / Excel open when relevant | Desktop automation needs the real UI |
| Optional: turn off Act without asking | Settings → P6 agent — restores scoped mutation prompts |
| Optional: Dry run | Settings → Safety — useful for cautious first live runs |
| Optional: `allowStagingSkillOps` | Only when intentionally testing candidate P6 skills |

### Vault discovery / install order

1. `p6Agent.vaultPath` (Settings → **P6 agent**)
2. Notes `vault.path` if that folder looks like a P6 vault
3. Env: `BLOQZ_P6_VAULT`, `P6_AGENT_VAULT`, or `DESKPILOT_P6_VAULT`
4. Sibling / common folders (`p6-agent-vault` next to the exe/cwd, `~\vaults\p6-agent-vault`, …)
5. Auto-clone `https://github.com/danieloforji1/p6-agent-vault` → `%LocalAppData%\DeskPilot\p6-agent-vault` (or minimal offline seed if git is unavailable)

### UI

| Control | Where |
|---------|--------|
| Act without asking / vault / P6 toggles | Settings → **P6 agent** |
| Mode combo (auto/discovery/skill/turbo) | Main window top bar |
| P6 Intelligence hub | Skills / Teach / Memory / Performance / Video |

Turbo may auto-execute **verified** generic desktop skills only — never unverified P6 candidates while staging ops stay off.

## Tests on Windows

```bat
dotnet test tests\DeskPilot.Tests\DeskPilot.Tests.csproj --filter FullyQualifiedName~P6
dotnet test tests\DeskPilot.Linux.Tests\DeskPilot.Linux.Tests.csproj --filter FullyQualifiedName~P6
```
