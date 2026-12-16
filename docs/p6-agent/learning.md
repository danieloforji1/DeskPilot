# Skill compilation, Teach Mode, corrections, video & performance

## Working code (feature-flagged)

| Piece | Behavior |
|-------|----------|
| `SkillCompiler` | **Deterministic** first pass: drops failures/undos/dup clicks, merges typing; never `allows_bulk`; never auto-verifies |
| `SkillAiRefiner` | **Always** on Teach Finish: parameterize demo values → `{{inputs}}` for reuse; uses **captured steps JSON**, not video; API/Ollama only; falls back to heuristic if the active profile cannot refine |
| `CorrectionRecorder` / `memory_record_correction` | Sanitized corrections → SQLite (`user_preference`) |
| `TeachSession` + teach_* + `TeachModeWindow` + `WindowsTeachUserCapture` | Red light = recording: user mouse/keyboard on authorized apps (Win32 hooks + UIA) and/or agent tool calls; skip password fields; finish → candidate. Flag: `teachUserCaptureEnabled` (default on) |
| `VideoLearningScaffold` | Local path ingest + SHA-256; probe FFmpeg/Whisper; skip missing deps; emit candidate stub for review |
| `PerformanceMetricsStore` | Measured samples only |
| `P6HubWindow` | Skills / Teach / Memory / Performance / Video panels |

## Untested on real P6/Excel desktops

- Teach soak against Primavera P6 Professional process identity (hooks implemented; needs live P6 validation)
- Actual FFmpeg keyframe extraction / Whisper transcription invocation
- Any claim that staging P6 skills are production-ready
- Linux user-input teach hooks (Windows only for now)

## Proposed

- Auto-invoke Whisper/FFmpeg with user opt-in profiles
- Visual reference classifiers for P6 dialogs
- Optimizer promotion with measured before/after on P6 hardware
