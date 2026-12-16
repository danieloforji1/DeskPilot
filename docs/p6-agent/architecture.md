# P6 runtime architecture (Phase 2 foundations)

```
User message
    │
    ▼
AgentSession.SendAsync
    │  (if p6Agent.enabled)
    ├─ P6AgentRuntime.PrepareTurnAsync
    │     ├─ MutationGate.BeginTask (clear prior approvals)
    │     ├─ ExperienceRecorder.BeginTask (sanitized intent)
    │     └─ MemoryRetriever → compact prompt prefix
    │
    ├─ Backend turn (system prompt ± vault AGENT_SYSTEM_PROMPT overlay)
    │     └─ ObservedToolHost
    │           └─ RecordingToolHost
    │                 └─ P6MutationGateToolHost  ← scoped approval
    │                       └─ Computer + Vault tools
    │                             └─ SafetyGuard (existing)
    │
    └─ P6AgentRuntime.OnTurnCompletedAsync
          └─ OutcomeClassifier → SqliteMemoryStore (FTS)
```

## Schema versioning

- Experience JSON: `schema_version = "2.0.0"` (aligned with p6-agent-vault).
- SQLite `schema_meta.version` starts at `1`; migrates forward in `SqliteMemoryStore`.

## Safety

- Existing `SafetyGuard` still runs inside `ComputerToolHost`.
- P6 gate adds **scoped** approval for high-impact tools when P6 mode is on.
- Approvals never carry across tasks (`BeginTask` clears them).
- `layer1_touch` experiences are rejected by the store (authoritative knowledge stays write-protected).

## Protocol-only (vault / later phases)

Reflection engine batching, skill promotion lifecycle automation, strategy selection
dashboard, full Skill Runner execution, and verified production P6 UI packs remain
documented in the vault under `learning/`, `skills/`, and `integration/`.
