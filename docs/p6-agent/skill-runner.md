# Deterministic Skill Runner (V3 Phase 1)

## What runs without an LLM between actions

`skill_run` loads a registered declarative skill and executes each allowlisted `op` in order
through the same guarded desktop tool host used by the agent:

`SafetyGuard` (inside `ComputerToolHost`) → `P6MutationGate` → recording → tool.

There is **no model call between ops**. Branching is limited to `on_failure: abort|continue|skip`
and bounded `wait_until` polling.

## Tools

| Tool | Behavior |
|------|----------|
| `skill_list` | List registry |
| `skill_plan` | Validate + show plan |
| `skill_route` | Alias/keyword match + conservative input extraction |
| `skill_run` | Deterministic execution |

## Settings (`p6Agent`)

```json
{
  "enabled": true,
  "skillRunnerEnabled": true,
  "skillRegistryPath": "",
  "allowStagingSkillOps": false,
  "skillRunnerRequireVerified": false,
  "suggestRoutedSkills": true,
  "teachModeEnabled": false,
  "videoLearningEnabled": false,
  "performanceUiEnabled": false
}
```

Built-in skills seed into `%LocalAppData%\DeskPilot\skills\` on first enable:
`skill.desktop.list_windows`, `focus_window`, `wait_settle`, `observe_ui`.

## Windows test

```bat
dotnet test tests\DeskPilot.Tests\DeskPilot.Tests.csproj --filter FullyQualifiedName~P6
dotnet test tests\DeskPilot.Linux.Tests\DeskPilot.Linux.Tests.csproj --filter FullyQualifiedName~P6
```

Manual: enable P6 mode, ask “list windows”, confirm the model calls `skill_run` (or call it yourself
via MCP), and watch multiple desktop tools fire from one skill without per-step LLM turns.
