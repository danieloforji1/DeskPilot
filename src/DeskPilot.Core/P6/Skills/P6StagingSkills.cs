namespace DeskPilot.Core.P6.Skills;

/// <summary>
/// Initial P6 / Excel skill library seeds. All are <c>candidate</c> with staging/read-first workflows.
/// Do not mark verified without real-app tests. No invented production UI selectors.
/// </summary>
public static class P6StagingSkills
{
    public static IReadOnlyList<SkillDefinition> All { get; } = new[]
    {
        ReadFirst(
            "skill.p6.locate_activity",
            "Locate activity",
            "Find an activity by Activity ID using UI observation (staging).",
            new[] { "locate activity", "find activity", "open activity" },
            "activity_id",
            "Activities window open; Activity ID known"),
        ReadFirst(
            "skill.p6.open_projects",
            "Open projects view",
            "Open or focus the P6 Projects window (staging).",
            new[] { "open projects", "show projects", "projects window" },
            null,
            "P6 Professional running"),
        ReadFirst(
            "skill.p6.read_layout",
            "Read current layout",
            "Observe the active P6 layout / columns via accessibility (staging).",
            new[] { "read layout", "current layout", "show layout" },
            null,
            "P6 window focused"),
        ReadFirst(
            "skill.p6.filter_clear",
            "Clear activity filter",
            "Clear the active activity filter (staging — untested selectors).",
            new[] { "clear filter", "clear activity filter", "remove filter" },
            null,
            "Activities window open"),
        ReadFirst(
            "skill.p6.filter_create",
            "Create activity filter",
            "Create a named activity filter (staging — untested selectors).",
            new[] { "create filter", "new activity filter", "make filter" },
            "filter_name",
            "Activities window open; filter name authorized"),
        ReadFirst(
            "skill.p6.read_dates",
            "Read activity dates",
            "Read Start/Finish (and related) fields for a selected or identified activity (staging).",
            new[] { "read dates", "show activity dates", "read start finish" },
            "activity_id",
            "Activity identified; read-only"),
        ReadFirst(
            "skill.p6.read_constraints",
            "Read constraints",
            "Read constraint type/date for an activity (staging).",
            new[] { "read constraints", "show constraints" },
            "activity_id",
            "Activity identified; read-only"),
        ReadFirst(
            "skill.p6.read_relationships",
            "Read relationships",
            "Read predecessors/successors for an activity (staging).",
            new[] { "read relationships", "show predecessors", "show successors" },
            "activity_id",
            "Activity identified; read-only"),
        ReadFirst(
            "skill.p6.negative_float",
            "Inspect negative float",
            "Locate activities with negative float and report (staging).",
            new[] { "negative float", "find negative float", "show negative float" },
            null,
            "Schedule calculated; Activities window available"),
        ReadFirst(
            "skill.p6.selected_data",
            "Read selected activity data",
            "Read fields for the currently selected activities (staging).",
            new[] { "selected activities", "read selection", "selected data" },
            null,
            "One or more activities selected"),
        MutationStaging(
            "skill.p6.rename_activity",
            "Rename activity",
            "Rename a single activity after identity verification (staging — never bulk).",
            new[] { "rename activity", "change activity name" },
            new[] { "activity_id", "new_name" },
            mutates: true),
        MutationStaging(
            "skill.p6.authorized_predecessor",
            "Add authorized predecessor",
            "Add one predecessor relationship after verification (staging).",
            new[] { "add predecessor", "link predecessor" },
            new[] { "activity_id", "predecessor_id" },
            mutates: true),
        MutationStaging(
            "skill.p6.authorized_rd_update",
            "Authorized remaining duration update",
            "Update remaining duration for one activity after verification (staging).",
            new[] { "update remaining duration", "set remaining duration", "update RD" },
            new[] { "activity_id", "remaining_duration" },
            mutates: true),
        ExcelStaging(
            "skill.excel.procurement_reconcile",
            "Excel procurement reconcile",
            "Reconcile a procurement tracker workbook against P6 data (staging).",
            new[] { "reconcile procurement", "procurement tracker", "excel reconcile" }),
        ExcelStaging(
            "skill.excel.change_register",
            "Change register",
            "Update or read a change register workbook with P6 cross-checks (staging).",
            new[] { "change register", "update change register" }),
    };

    private static SkillDefinition ReadFirst(
        string id, string name, string purpose, string[] aliases, string? primaryInput, string precondition)
    {
        var inputs = new List<SkillInput>();
        if (primaryInput != null)
            inputs.Add(new SkillInput { Name = primaryInput, Type = "string", Required = true });

        var workflow = new List<SkillStep>
        {
            new()
            {
                Step = 1,
                Op = "focus_window",
                Description = "Focus Primavera P6 (title match — staging)",
                UntestedDesktop = true,
                Args = { ["title"] = "Primavera P6" },
            },
            new()
            {
                Step = 2,
                Op = "observe_a11y",
                Description = "Observe UI elements (prefer UIA over coordinates)",
                UntestedDesktop = true,
                Args = { ["max"] = "80", ["filter"] = primaryInput != null ? "{{" + primaryInput + "}}" : "" },
            },
            new()
            {
                Step = 3,
                Op = "propose",
                Description = "Propose next verified action; do not invent selectors",
                Args = { ["message"] = "Staging skill: verify Activity/Project identity before any mutation. " + purpose },
            },
            new()
            {
                Step = 4,
                Op = "report",
                Description = "Report observation / staging status",
                Args = { ["message"] = name + " (candidate/staging — not verified on this desktop)" },
            },
        };

        return new SkillDefinition
        {
            SkillId = id,
            Name = name,
            Purpose = purpose,
            Aliases = aliases.ToList(),
            Application = "P6_Professional",
            Status = "candidate",
            RiskLevel = "read",
            Version = "0.1.0-staging",
            Inputs = inputs,
            Preconditions = { precondition, "Candidate only — validate on staging schedule" },
            Postconditions = { "Observation or proposal reported; no schedule mutation claimed" },
            Verification = { "Human review of UIA observation", "Do not treat as verified_success without independent evidence" },
            KnownLimitations =
            {
                "Candidate/staging — untested_desktop selectors",
                "Do not mark verified without real P6 Professional tests",
                "Never invent Activity/Project IDs",
            },
            Workflow = workflow,
            MutatesSchedule = false,
            AllowsBulk = false,
            Stats = new SkillStats(),
        };
    }

    private static SkillDefinition MutationStaging(
        string id, string name, string purpose, string[] aliases, string[] inputNames, bool mutates)
    {
        var inputs = inputNames.Select(n => new SkillInput { Name = n, Type = "string", Required = true }).ToList();
        return new SkillDefinition
        {
            SkillId = id,
            Name = name,
            Purpose = purpose,
            Aliases = aliases.ToList(),
            Application = "P6_Professional",
            Status = "candidate",
            RiskLevel = "high",
            Version = "0.1.0-staging",
            Inputs = inputs,
            Preconditions =
            {
                "Staging DB / synthetic schedule only",
                "Scoped user approval required for mutations",
                "Verify DB, Project, Activity identity before edit",
            },
            AuthorizationRequirements = { "scoped_mutation_approval", "staging_environment" },
            Postconditions = { "Mutation proposed or aborted; bulk never implied" },
            Verification = { "Independent field re-read after change", "Human confirmation on staging" },
            KnownLimitations =
            {
                "Candidate/staging — not production_eligible",
                "allows_bulk is false and must stay false until verified with authorized set",
                "Requires p6Agent.allowStagingSkillOps to execute desktop steps",
            },
            Workflow =
            {
                new SkillStep
                {
                    Step = 1,
                    Op = "focus_window",
                    Description = "Focus P6",
                    UntestedDesktop = true,
                    Args = { ["title"] = "Primavera P6" },
                },
                new SkillStep
                {
                    Step = 2,
                    Op = "observe_a11y",
                    Description = "Verify activity identity via UIA before mutation",
                    UntestedDesktop = true,
                    Args = { ["filter"] = "{{" + inputNames[0] + "}}", ["max"] = "60" },
                },
                new SkillStep
                {
                    Step = 3,
                    Op = "propose",
                    Description = "Propose single-target mutation (never bulk)",
                    Args = { ["message"] = purpose + " — awaiting scoped approval; staging only." },
                },
                new SkillStep
                {
                    Step = 4,
                    Op = "report",
                    Description = "Report that mutation was not auto-applied",
                    Args = { ["message"] = name + ": candidate skill stopped at propose (no auto-apply)." },
                },
            },
            MutatesSchedule = mutates,
            AllowsBulk = false,
            Stats = new SkillStats(),
        };
    }

    private static SkillDefinition ExcelStaging(string id, string name, string purpose, string[] aliases) =>
        new()
        {
            SkillId = id,
            Name = name,
            Purpose = purpose,
            Aliases = aliases.ToList(),
            Application = "Excel",
            Status = "candidate",
            RiskLevel = "medium",
            Version = "0.1.0-staging",
            Inputs =
            {
                new SkillInput { Name = "workbook_hint", Type = "string", Required = false },
            },
            Preconditions = { "Authorized workbook open", "Staging / non-production data" },
            Postconditions = { "Observation reported; writes gated" },
            Verification = { "Sheet name confirmed before typing", "Human review of reconcile deltas" },
            KnownLimitations =
            {
                "No dedicated Excel API — uses desktop tools",
                "Candidate/staging only",
            },
            Workflow =
            {
                new SkillStep
                {
                    Step = 1,
                    Op = "focus_window",
                    Description = "Focus Excel",
                    UntestedDesktop = true,
                    Args = { ["title"] = "Excel" },
                },
                new SkillStep
                {
                    Step = 2,
                    Op = "excel_read",
                    Description = "Observe spreadsheet UI (staging)",
                    UntestedDesktop = true,
                    Args = { ["filter"] = "{{workbook_hint}}" },
                },
                new SkillStep
                {
                    Step = 3,
                    Op = "propose",
                    Description = "Propose reconcile steps",
                    Args = { ["message"] = purpose },
                },
                new SkillStep
                {
                    Step = 4,
                    Op = "report",
                    Description = "Report staging status",
                    Args = { ["message"] = name + " (candidate/staging)" },
                },
            },
            MutatesSchedule = false,
            AllowsBulk = false,
            Stats = new SkillStats(),
        };
}
