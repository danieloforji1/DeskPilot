# Skill compilation, Teach Mode, corrections, video & performance

## Working code (feature-flagged)

| Piece | Behavior |
|-------|----------|
| `SkillCompiler` | Candidate skills from experience tool calls or teach steps; drops failures; never `allows_bulk`; never auto-verifies |
| `CorrectionRecorder` / `memory_record_correction` | Sanitized corrections → SQLite (`user_preference`) |
| `TeachSession` + teach_* + `TeachModeWindow` | Authorized processes; skip password-like typing; finish → candidate |
| `VideoLearningScaffold` | Local path ingest + SHA-256; probe FFmpeg/Whisper; skip missing deps; emit candidate stub for review |
| `PerformanceMetricsStore` | Measured samples only |
| `P6HubWindow` | Skills / Teach / Memory / Performance / Video panels |

## Untested on real P6/Excel desktops

- Continuous UIA event hooks without agent tools
- Teach soak against Primavera P6 Professional process identity
- Actual FFmpeg keyframe extraction / Whisper transcription invocation
- Any claim that staging P6 skills are production-ready

## Proposed

- Auto-invoke Whisper/FFmpeg with user opt-in profiles
- Visual reference classifiers for P6 dialogs
- Optimizer promotion with measured before/after on P6 hardware
