# P6 runtime architecture (V3 Phase 1–5 foundations)

```
User message
    │
    ▼
AgentSession.SendAsync
    │  (if p6Agent.enabled)
    ├─ P6AgentRuntime.PrepareTurnAsync
    │     ├─ MutationGate.BeginTask (clear prior approvals)
    │     ├─ ExperienceRecorder.BeginTask (mode/skill context)
    │     ├─ TaskRouter hint (high-confidence → prefer skill_run)
    │     └─ MemoryRetriever → compact prompt prefix
    │
    ├─ Backend turn (system prompt ± vault AGENT_SYSTEM_PROMPT overlay)
    │     └─ ObservedToolHost
    │           └─ Composite
    │                 ├─ RecordingToolHost → P6MutationGate → Computer/Vault (+ SafetyGuard)
    │                 │     └─ optional TeachSession feed (authorized apps; skip secrets)
    │                 ├─ SkillToolHost (skill_list/plan/route/run)
    │                 │     └─ skill_run → SkillRunner (NO LLM between ops) + measured perf sample
    │                 └─ LearningToolHost (skill_compile, corrections, teach_*, video_*, performance_*)
    │
    └─ P6AgentRuntime.OnTurnCompletedAsync
          └─ OutcomeClassifier → SqliteMemoryStore (FTS)
```

Teach Mode UI (`TeachModeWindow`) shares the same `TeachSession` instance as the tool host.
Video/Performance are scaffolds behind feature flags — see [learning.md](./learning.md).


## Skill Registry

`%LocalAppData%/DeskPilot/skills/*.skill.json` (override with `p6Agent.skillRegistryPath`).
Seeded with generic verified desktop primitives on first enable.


## Schema versioning

- Experience JSON: `schema_version = "2.0.0"` (aligned with p6-agent-vault).
- SQLite `schema_meta.version` starts at `1`; migrates forward in `SqliteMemoryStore`.

## Safety

- Existing `SafetyGuard` still runs inside `ComputerToolHost`.
- P6 gate adds **scoped** approval for high-impact tools when P6 mode is on.
- Approvals never carry across tasks (`BeginTask` clears them).
- `layer1_touch` experiences are rejected by the store (authoritative knowledge stays write-protected).

## Still protocol-only / not claimed

Automatic skill promotion, execution optimizer with measured before/after on P6,
full video extraction pipeline, and verified production P6 UI packs remain vault /
future work. See [learning.md](./learning.md).
