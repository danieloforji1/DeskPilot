# Skill compilation, Teach Mode, corrections, video & performance scaffolds

Honest status for V3 Phase 2–5 (feature-flagged; defaults **off** except when `p6Agent.enabled` is on for compile/correction tools).

## Implemented (unit-tested on Linux CI)

| Piece | What it does | Untested on real P6/Excel desktop |
|-------|----------------|-----------------------------------|
| `SkillCompiler` | Builds **candidate** skills from experience tool calls or teach steps; drops fail/blocked; never sets `allows_bulk`; never auto-verifies | End-to-end compile from a live successful P6 run |
| `CorrectionRecorder` + `memory_record_correction` | Sanitized user corrections → SQLite with `confidence=user_preference` | Retrieval quality in long-running operator sessions |
| `TeachSession` + teach_* tools | Authorized-process capture; skips password-like typing; finish → candidate | Continuous UIA event hook without agent tools; production P6 process identity |
| WPF `TeachModeWindow` | Start/pause/resume/remove/finish UI with recording indicator | Manual Windows UI Automation soak |
| `VideoLearningScaffold` + video_* tools | Provenance register/list only | FFmpeg, Whisper, OCR, vision extraction |
| `PerformanceMetricsStore` + `performance_summary` | **Measured** samples only (skill_run / turns) | Before/after turbo acceptance criteria on real hardware |

## Feature flags (`settings.json` → `p6Agent`, or Settings → Advanced)

```json
{
  "p6Agent": {
    "enabled": true,
    "skillRunnerEnabled": true,
    "teachModeEnabled": true,
    "videoLearningEnabled": false,
    "performanceUiEnabled": false,
    "allowStagingSkillOps": false,
    "recordExperiences": true
  }
}
```

- **Teach Mode toolbar button** appears only when `enabled` + `teachModeEnabled`.
- **Video / Performance** tools appear only when their flags are on. Video does **not** download or transcribe in this build.

## Tools

| Tool | Requires |
|------|----------|
| `skill_compile` | `enabled` + `experience_id` of a recorded experience |
| `memory_record_correction` | `enabled` |
| `teach_start` / `pause` / `resume` / `status` / `remove_step` / `finish` / `cancel` | `teachModeEnabled` |
| `video_register` / `video_list` | `videoLearningEnabled` |
| `performance_summary` | `performanceUiEnabled` |

## Hard rules honored

- Candidates only — no auto-verify, no auto-promote.
- `allows_bulk` never set by the compiler.
- Teach: authorized apps/session; no credential capture; clear recording indicator.
- Video: authorized provenance only; video ≠ verified.
- Performance: no fabricated metrics.

## Not claimed

- Verified production P6 UI selectors or turbo rename demos with measured speedups.
- Full video pipeline (audio → transcript → keyframes → candidate).
- Automatic skill composition / optimizer promotion loops.
