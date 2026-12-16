# Bloqz Pilot (DeskPilot fork) source audit (for P6 integration)

Verified against `danieloforji1/DeskPilot` source on branch work for P6 Phase 2.
Date: 2026-12-16.

## Architecture map

| Area | Location | Notes |
|------|----------|-------|
| Agent loop | `src/DeskPilot.Core/Agent/AgentSession.cs` | Owns tools, backends, turns; `SendAsync` → backend `RunTurnAsync` |
| Session hooks (tests) | `Agent/AgentSessionHooks.cs` | Optional tool/MCP/workdir injection |
| Tool observation | `Runtime/ToolHosts.cs` → `ObservedToolHost` | Step limit, stop, ToolCall/Result events |
| Computer tools | `Tools/ComputerToolHost*.cs` | screenshot, zoom, click, type, keys, windows, UIA, launch, clipboard, shell |
| UIA (Windows) | `Desktop.Windows/UiAutomationInspector.cs` | `ui_elements` |
| Screenshots | `Desktop.Windows/WindowsScreenCapture.cs` (+ Linux Wayland/X11) | Coordinate mapping via `CoordinateMapper` |
| Vault / knowledge | `Vault/VaultToolHost.cs`, `VaultIndex`, `VaultPathGuard` | search/read/list/append; Obsidian-friendly |
| Persistence | `Settings/SettingsStore.cs`, `AppPaths` | `%AppData%/DeskPilot/settings.json`; no experiential memory before P6 |
| Permissions / safety | `Safety/SafetyGuard.cs` + `IUserConfirmation` | UAC, own-window, blocked procs, admin rules, confirm modes |
| Providers | `Backends/Cli`, `Http`, `Acp` | Claude CLI, Anthropic, OpenAI-compatible, Ollama, ACP |
| Costs / tokens | `TurnStats` on `TurnResult` | Input/output tokens + optional `CostUsd` from backends |
| Prompts | `Prompts/PromptBuilder.cs`, `DefaultPrompts.cs` | Custom system prompt + user instructions |
| Tests | `tests/DeskPilot.Tests`, `tests/DeskPilot.Linux.Tests` | Safety, vault, tools, session, HTTP, MCP |

## Reuse vs implement

| Capability | Verdict |
|------------|---------|
| Computer-use + UIA + screenshots | **Reuse** |
| Vault search/read as knowledge root | **Reuse** (point at p6-agent-vault) |
| SafetyGuard + confirmation dialog | **Reuse** + **extend** with P6 mutation gate |
| Experiential SQLite memory | **Missing → implemented** (`P6/Memory`) |
| Automatic experience recorder | **Missing → implemented** (tool + turn hooks) |
| Pre-task memory retrieval | **Missing → implemented** |
| Outcome taxonomy (uncertain ≠ success) | **Missing → implemented** |
| Skill Runner | **Missing → stub** (validate/plan; no full desktop drive) |
| Learning dashboard | **Out of scope** |
| Production-ready P6 selectors | **Do not invent** — staging only |

## Integration seams used

1. Wrap tool stack inside `AgentSession` before `ObservedToolHost`.
2. Prefetch memories in `SendAsync` when `p6Agent.enabled`.
3. Append vault `AGENT_SYSTEM_PROMPT.md` via `PromptContext.P6Overlay`.
4. Persist experience on `TurnCompleted` through `P6AgentRuntime`.

## Feature flag

`AppSettings.P6Agent.Enabled` defaults to `false`. Non-P6 users see no behavior change.
