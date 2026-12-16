using DeskPilot.Core.P6.Skills;
using DeskPilot.Core.P6.Video;

namespace DeskPilot.Linux.Tests;

public class P6ModeAndStagingTests
{
    [Fact]
    public void Mode_selector_auto_picks_turbo_for_verified_high_confidence()
    {
        var decision = new ModeSelector().Decide(AgentExecutionMode.Auto, "list windows", BuiltInSkills.All);
        Assert.Equal(AgentExecutionMode.Turbo, decision.Effective);
        Assert.True(decision.CanAutoExecute);
        Assert.Equal("skill.desktop.list_windows", decision.Route.Skill?.SkillId);
    }

    [Fact]
    public void Mode_selector_forced_discovery_never_auto_executes()
    {
        var decision = new ModeSelector().Decide(AgentExecutionMode.Discovery, "list windows", BuiltInSkills.All);
        Assert.Equal(AgentExecutionMode.Discovery, decision.Effective);
        Assert.False(decision.CanAutoExecute);
    }

    [Fact]
    public void Mode_selector_turbo_falls_back_when_only_candidate_matches()
    {
        var skills = P6StagingSkills.All;
        var decision = new ModeSelector().Decide(AgentExecutionMode.Turbo, "locate activity", skills);
        Assert.Equal(AgentExecutionMode.Discovery, decision.Effective);
        Assert.False(decision.CanAutoExecute);
    }

    [Fact]
    public void Registry_seeds_p6_staging_candidates_not_verified()
    {
        var root = Path.Combine(Path.GetTempPath(), "deskpilot-p6-seeds-" + Guid.NewGuid().ToString("N"));
        var registry = new SkillRegistry(root);
        registry.EnsureCreated(seedBuiltIns: true);

        var locate = registry.Get("skill.p6.locate_activity");
        Assert.NotNull(locate);
        Assert.Equal("candidate", locate!.Status);
        Assert.False(locate.AllowsBulk);
        Assert.Contains(locate.Workflow, s => s.UntestedDesktop);

        var rename = registry.Get("skill.p6.rename_activity");
        Assert.NotNull(rename);
        Assert.True(rename!.MutatesSchedule);
        Assert.Equal("candidate", rename.Status);
        Assert.Empty(SkillValidator.Validate(rename));

        Assert.NotNull(registry.Get("skill.excel.procurement_reconcile"));
        Assert.True(P6StagingSkills.All.Count >= 14);
        Assert.All(P6StagingSkills.All, s => Assert.Equal("candidate", s.Status));
        Assert.All(P6StagingSkills.All, s => Assert.False(s.AllowsBulk));
        Assert.All(P6StagingSkills.All, s => Assert.Empty(SkillValidator.Validate(s)));
    }

    [Fact]
    public void Video_ingest_local_and_pipeline_emits_candidate_without_ffmpeg()
    {
        var root = Path.Combine(Path.GetTempPath(), "deskpilot-video-" + Guid.NewGuid().ToString("N"));
        var media = Path.Combine(root, "sample.bin");
        Directory.CreateDirectory(root);
        File.WriteAllBytes(media, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });

        var video = new VideoLearningScaffold(Path.Combine(root, "jobs"));
        var job = video.Register("demo", authorizedByUser: true, localPath: media);
        Assert.Equal(nameof(VideoLearningScaffold.Stage.MediaIngested), job.Stage);
        Assert.False(string.IsNullOrWhiteSpace(job.MediaSha256));

        var skillsRoot = Path.Combine(root, "skills");
        var registry = new SkillRegistry(skillsRoot);
        registry.EnsureCreated(seedBuiltIns: false);
        var done = video.RunPipeline(job.JobId, emitCandidateSkill: true, registry: registry);
        Assert.Equal(nameof(VideoLearningScaffold.Stage.NeedsHumanReview), done.Stage);
        Assert.False(string.IsNullOrWhiteSpace(done.CandidateSkillId));
        var skill = registry.Get(done.CandidateSkillId!);
        Assert.NotNull(skill);
        Assert.Equal("candidate", skill!.Status);
        Assert.False(skill.AllowsBulk);
        Assert.Contains(skill.KnownLimitations, l => l.Contains("Video", StringComparison.OrdinalIgnoreCase) || l.Contains("verified", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Video_rejects_remote_url_as_local_path()
    {
        var root = Path.Combine(Path.GetTempPath(), "deskpilot-video-url-" + Guid.NewGuid().ToString("N"));
        var video = new VideoLearningScaffold(root);
        var job = video.Register("x", authorizedByUser: true);
        Assert.ThrowsAny<Exception>(() => video.IngestLocal(job.JobId, "https://example.com/a.mp4"));
    }
}
