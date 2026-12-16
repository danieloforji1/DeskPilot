# Skill compilation, Teach Mode, corrections, video & performance

## Working code (feature-flagged)

| Piece | Behavior |
|-------|----------|
| `SkillCompiler` | **Deterministic** first pass: drops failures/undos/dup clicks, merges typing; runs `SkillDemoCleaner`; never `allows_bulk`; never auto-verifies |
| `SkillDemoCleaner` | Heuristic: clear `untested_desktop` on allowlisted ops; collapse clipboard/backspace rewrite demos → focus/observe/`ui_type {{new_name}}`; drop raw-coord clicks |
| `SkillAiRefiner` | **Always** on Teach Finish: prefer **non-staging** ops + `{{inputs}}`; uses captured steps JSON (not video); optional stronger `skillHealModelOverride`; falls back to cleaner if API unavailable |
| `SkillSelfHeal` / `skill_heal` | Getting-better loop: on `skill_run` block/fail (or Hub **AI clean / heal**), rewrite messy candidates and register `skill.candidate.healed.*` for retry with required inputs |
| `CorrectionRecorder` / `memory_record_correction` | Sanitized corrections → SQLite (`user_preference`) |
| `TeachSession` + teach_* + `TeachModeWindow` + `WindowsTeachUserCapture` | Red light = recording: user mouse/keyboard on authorized apps (Win32 hooks + UIA) and/or agent tool calls; skip password fields; finish → candidate. Flag: `teachUserCaptureEnabled` (default on) |
| `VideoLearningScaffold` | Local path ingest + SHA-256; probe FFmpeg/Whisper; skip missing deps; emit candidate stub for review |
| `PerformanceMetricsStore` | Measured samples only |
| `P6HubWindow` | Skills / Teach / Memory / Performance / Video panels (+ delete + AI clean/heal) |

## Untested on real P6/Excel desktops

- Teach soak against Primavera P6 Professional process identity (hooks implemented; needs live P6 validation)
- Actual FFmpeg keyframe extraction / Whisper transcription invocation
- Any claim that staging P6 skills are production-ready
- Linux user-input teach hooks (Windows only for now)
- End-to-end self-heal against live P6 rename (heuristic path covered by unit tests)

## Proposed

- Auto-invoke Whisper/FFmpeg with user opt-in profiles
- Visual reference classifiers for P6 dialogs
- Optimizer promotion with measured before/after on P6 hardware
- Promote healed candidates to verified only after measured success + human confirm
