# Skill operation → DeskPilot tool map

Source of truth in code: `DeskPilot.Core.P6.Skills.SkillOpMap`.

| Skill `op` | DeskPilot tool | Notes |
|------------|----------------|-------|
| `observe_a11y` | `ui_elements` | Accessibility tree |
| `observe_ui` | `ui_elements` | Filtered element props |
| `screenshot_crop` | `zoom` | Region capture |
| `screenshot_full` | `screenshot` | Full controlled monitor |
| `keyboard` | `press_keys` | Prefer over coordinates |
| `ui_click` | `click` | **Staging** — mark `untested_desktop` |
| `ui_type` | `type_text` | Focused control |
| `excel_read` | `ui_elements` | **Staging** — no Excel API yet |
| `excel_write` | `type_text` | **Staging** — gated mutation |
| `vault_read` | `vault_read` | Vault FS |
| `validate` | *(local)* | Outcome checks |
| `checkpoint` | `screenshot` | Intermediate observe |
| `propose` | *(local)* | Needs scoped approval |
| `apply` | `click` | **Staging** — never auto-approve |
| `report` | *(local)* | User summary |

Unknown ops are rejected by `SkillValidator`. Production/verified skills may not
include `untested_desktop` steps. The Skill Runner stub validates and plans only;
it does not drive the desktop in this slice.
