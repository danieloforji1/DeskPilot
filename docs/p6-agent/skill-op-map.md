# Skill operation → Bloqz Pilot tool map

Source of truth in code: `DeskPilot.Core.P6.Skills.SkillOpMap`.

| Skill `op` | Bloqz Pilot / DeskPilot tool | Notes |
|------------|----------------|-------|
| `list_windows` | `list_windows` | Generic primitive |
| `focus_window` | `focus_window` | Generic primitive |
| `wait` | `wait` | Bounded settle |
| `wait_until` | *(local poll)* | Poll observe tool until contains |
| `observe_a11y` | `ui_elements` | Accessibility tree |
| `observe_ui` | `ui_elements` | Filtered element props |
| `screenshot_crop` | `zoom` | Region capture |
| `screenshot_full` | `screenshot` | Full controlled monitor |
| `keyboard` | `press_keys` | Prefer over coordinates |
| `ui_type` | `type_text` | Focused control |
| `scroll` / `move_mouse` / `get_clipboard` | same-named tools | Generic |
| `vault_read` | `vault_read` | Vault FS |
| `validate` / `propose` / `report` | *(local)* | No desktop tool |
| `checkpoint` | `screenshot` + assert | Observe then expected_state |
| `ui_click` / `drag` / `launch` / `apply` / `excel_*` / `set_clipboard` | mapped tools | **Staging** |

Unknown ops are rejected. Staging ops require `untested_desktop` and
`p6Agent.allowStagingSkillOps=true` to execute. The Skill Runner drives the
desktop through the guarded `IToolHost` with **no LLM between ops**.
