using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DeskPilot.Core.P6.Skills;
using DeskPilot.Core.Settings;

namespace DeskPilot.Core.P6.Learning;

/// <summary>
/// Optional LLM pass after deterministic teach compile. Turns a demo-specific candidate into a
/// reusable parameterized skill (different activity names / typed values next time). Never
/// auto-verifies; never sets <c>allows_bulk</c>. Falls back to the heuristic skill on failure.
/// </summary>
public sealed class SkillAiRefiner
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly HttpClient _http;
    private readonly Func<ProviderProfile, string> _resolveApiKey;

    public SkillAiRefiner(HttpClient? http = null, Func<ProviderProfile, string>? resolveApiKey = null)
    {
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(90) };
        _resolveApiKey = resolveApiKey ?? SecretProtector.ResolveApiKey;
    }

    public sealed record RefineResult(bool Ok, SkillDefinition? Skill, string Detail, IReadOnlyList<string> Warnings);

    public bool SupportsProfile(ProviderProfile profile) =>
        profile.Kind is ProviderKind.OpenAiCompatible or ProviderKind.AnthropicApi or ProviderKind.Ollama;

    public async Task<RefineResult> TryRefineAsync(
        SkillDefinition heuristic,
        string purpose,
        string application,
        ProviderProfile profile,
        CancellationToken ct = default,
        string? failureContext = null,
        string? modelOverride = null)
    {
        // Deterministic pre-clean so AI (or fallback) never keeps clipboard/coord demos as-is.
        var cleaned = SkillDemoCleaner.Clean(heuristic);
        heuristic = cleaned.Skill;

        if (!SupportsProfile(profile))
        {
            return cleaned.Changed
                ? new RefineResult(true, heuristic,
                    "AI refine unavailable (need OpenAI-compatible / Anthropic API / Ollama). Applied heuristic demo cleaner instead.",
                    cleaned.Warnings)
                : new RefineResult(false, null,
                    "AI refine needs an OpenAI-compatible, Anthropic API, or Ollama profile (Claude Code CLI cannot do a JSON-only refine yet).",
                    cleaned.Warnings);
        }

        var apiKey = _resolveApiKey(profile) ?? "";
        if (profile.Kind != ProviderKind.Ollama && string.IsNullOrWhiteSpace(apiKey))
        {
            return cleaned.Changed
                ? new RefineResult(true, heuristic, "No API key — applied heuristic demo cleaner.", cleaned.Warnings)
                : new RefineResult(false, null, "No API key for the active profile — AI refine skipped.", cleaned.Warnings);
        }

        var allowedOps = string.Join(", ", SkillOpMap.AllowlistedOps);
        var nonStaging = string.Join(", ", SkillOpMap.All.Where(m => !m.StagingOnly).Select(m => m.Op));
        var draftJson = JsonSerializer.Serialize(heuristic, JsonOpts);
        var healBlock = string.IsNullOrWhiteSpace(failureContext)
            ? ""
            : "\nSELF-HEAL CONTEXT (skill failed or was blocked at runtime — fix the root cause):\n" + failureContext.Trim() + "\n";
        var userPrompt =
            "You refine a Bloqz Pilot Teach Mode skill draft into a REUSABLE candidate skill that can run with default safety (allowStagingSkillOps=false).\n" +
            "Goals:\n" +
            "1) Remove mistaken / exploratory / undo / clipboard rewrite / backspace cleanup steps; keep the successful intent only.\n" +
            "2) Parameterize demo-specific values (typed text, activity names, filters, window titles) as inputs with {{name}} placeholders in args.\n" +
            "3) Prefer NON-STAGING ops so skill_run works without allowStagingSkillOps: " + nonStaging + ".\n" +
            "   - Prefer: list_windows, focus_window, observe_a11y, keyboard, ui_type, wait, wait_until, validate, propose, report.\n" +
            "   - Avoid ui_click / drag / set_clipboard / launch / apply unless absolutely required; never keep raw x,y clicks.\n" +
            "   - Replace ctrl+c / Backspace loops / ctrl+v demos with: focus_window → observe_a11y → keyboard ctrl+a → ui_type {{new_name}} → keyboard enter.\n" +
            "4) Do NOT set untested_desktop on non-staging ops (focus_window, observe_a11y, ui_type, keyboard, …).\n" +
            "5) Declare every {{placeholder}} in inputs[] with required=true when needed for skill_run.\n" +
            "6) Add 2–5 natural-language aliases for routing.\n" +
            "7) status must be \"candidate\"; allows_bulk must be false; mutates_schedule false unless clearly a schedule mutation.\n" +
            "8) Only use these ops: " + allowedOps + "\n" +
            "9) Respond with ONLY a JSON object matching the skill schema (no markdown fences).\n" +
            healBlock + "\n" +
            "Task purpose: " + purpose + "\n" +
            "Application: " + application + "\n\n" +
            "Draft skill JSON:\n" + draftJson;

        string raw;
        try
        {
            raw = profile.Kind == ProviderKind.AnthropicApi
                ? await CompleteAnthropicAsync(profile, apiKey, userPrompt, ct, modelOverride).ConfigureAwait(false)
                : await CompleteOpenAiAsync(profile, apiKey, userPrompt, ct, modelOverride).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return cleaned.Changed
                ? new RefineResult(true, heuristic, "AI refine request failed (" + ex.Message + "). Kept heuristic cleaner output.", cleaned.Warnings)
                : new RefineResult(false, null, "AI refine request failed: " + ex.Message, cleaned.Warnings);
        }

        if (!TryParseSkill(raw, out var skill, out var parseError) || skill == null)
        {
            return cleaned.Changed
                ? new RefineResult(true, heuristic, (parseError ?? "parse failed") + " — kept heuristic cleaner output.", cleaned.Warnings)
                : new RefineResult(false, null, parseError ?? "Could not parse AI skill JSON.", cleaned.Warnings);
        }

        if (!TryHarden(skill, heuristic, purpose, application, out var hardenError))
        {
            return cleaned.Changed
                ? new RefineResult(true, heuristic, (hardenError ?? "harden failed") + " — kept heuristic cleaner output.", cleaned.Warnings)
                : new RefineResult(false, null, hardenError ?? "AI skill harden failed.", cleaned.Warnings);
        }

        // Second cleaner pass after AI (clears leftover staging flags / coords).
        var post = SkillDemoCleaner.Clean(skill);
        skill = post.Skill;

        var errors = SkillValidator.Validate(skill).ToList();
        if (errors.Count > 0)
        {
            return cleaned.Changed
                ? new RefineResult(true, heuristic, "AI skill failed validation: " + string.Join("; ", errors) + " — kept heuristic cleaner output.", cleaned.Warnings)
                : new RefineResult(false, null, "AI skill failed validation: " + string.Join("; ", errors), cleaned.Warnings);
        }

        var warnings = new List<string>(cleaned.Warnings);
        warnings.AddRange(post.Warnings);
        warnings.Add(string.IsNullOrWhiteSpace(failureContext)
            ? "AI refined for reuse: demo literals → {{inputs}}; prefer non-staging ops."
            : "AI self-heal refined skill after runtime failure/block.");
        return new RefineResult(true, skill, "AI refine succeeded.", warnings);
    }

    private static bool TryHarden(SkillDefinition skill, SkillDefinition heuristic, string purpose, string application, out string? error)
    {
        error = null;
        skill.Status = "candidate";
        skill.AllowsBulk = false;
        skill.MutatesSchedule = false;
        if (string.IsNullOrWhiteSpace(skill.Purpose)) skill.Purpose = purpose;
        if (string.IsNullOrWhiteSpace(skill.Application)) skill.Application = application;
        if (string.IsNullOrWhiteSpace(skill.SkillId))
            skill.SkillId = heuristic.SkillId.Replace("skill.candidate.", "skill.candidate.ai.", StringComparison.Ordinal);
        else if (!skill.SkillId.Contains("candidate", StringComparison.OrdinalIgnoreCase))
            skill.SkillId = "skill.candidate.ai." + Regex.Replace(skill.SkillId.Trim(), @"^skill\.", "");
        if (!skill.SkillId.Contains(".ai.", StringComparison.Ordinal))
            skill.SkillId = skill.SkillId.Replace("skill.candidate.", "skill.candidate.ai.", StringComparison.Ordinal);
        skill.KnownLimitations ??= new List<string>();
        if (!skill.KnownLimitations.Any(l => l.Contains("AI refined", StringComparison.OrdinalIgnoreCase)))
            skill.KnownLimitations.Insert(0, "AI refined from teach demo — human review required; not auto-verified");
        if (!skill.KnownLimitations.Any(l => l.Contains("allows_bulk", StringComparison.OrdinalIgnoreCase)))
            skill.KnownLimitations.Add("allows_bulk forced false");

        var cleaned = new List<SkillStep>();
        foreach (var step in skill.Workflow)
        {
            if (!SkillOpMap.IsKnownOp(step.Op))
            {
                error = "AI returned unknown op '" + step.Op + "'.";
                return false;
            }
            var map = SkillOpMap.Get(step.Op)!;
            // Staging-only ops must be flagged; allowlisted ops must NOT carry untested_desktop
            // or skill_run blocks them when allowStagingSkillOps is false.
            step.UntestedDesktop = map.StagingOnly;
            cleaned.Add(step);
        }
        if (cleaned.Count == 0)
        {
            error = "AI returned no usable workflow steps.";
            return false;
        }
        for (var i = 0; i < cleaned.Count; i++) cleaned[i].Step = i + 1;
        skill.Workflow = cleaned;
        skill.Stats ??= new SkillStats();
        return true;
    }

    internal static bool TryParseSkill(string raw, out SkillDefinition? skill, out string? error)
    {
        skill = null;
        error = null;
        var text = raw.Trim();
        if (text.StartsWith("```", StringComparison.Ordinal))
        {
            var start = text.IndexOf('{');
            var end = text.LastIndexOf('}');
            if (start >= 0 && end > start) text = text[start..(end + 1)];
        }
        else
        {
            var start = text.IndexOf('{');
            var end = text.LastIndexOf('}');
            if (start >= 0 && end > start) text = text[start..(end + 1)];
        }

        try
        {
            skill = JsonSerializer.Deserialize<SkillDefinition>(text, JsonOpts);
            if (skill == null || skill.Workflow.Count == 0)
            {
                error = "AI returned empty skill workflow.";
                skill = null;
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            error = "AI JSON parse error: " + ex.Message;
            return false;
        }
    }

    private async Task<string> CompleteOpenAiAsync(ProviderProfile profile, string apiKey, string userPrompt, CancellationToken ct, string? modelOverride = null)
    {
        var baseUrl = (profile.BaseUrl ?? "").Trim().TrimEnd('/');
        if (string.IsNullOrWhiteSpace(baseUrl))
            baseUrl = profile.Kind == ProviderKind.Ollama ? "http://127.0.0.1:11434/v1" : "https://api.openai.com/v1";
        if (!baseUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase) && profile.Kind == ProviderKind.Ollama)
            baseUrl += "/v1";

        var model = !string.IsNullOrWhiteSpace(modelOverride)
            ? modelOverride.Trim()
            : (string.IsNullOrWhiteSpace(profile.Model) ? "gpt-4o-mini" : profile.Model);

        // Omit temperature by default — many current models reject non-default values (HTTP 400).
        // Only send when the active profile explicitly sets Temperature.
        return await SendOpenAiAsync(baseUrl, apiKey, model, userPrompt, profile.Temperature, ct).ConfigureAwait(false);
    }

    private async Task<string> SendOpenAiAsync(
        string baseUrl, string apiKey, string model, string userPrompt, double? temperature, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["model"] = model,
            ["messages"] = new JsonArray
            {
                new JsonObject
                {
                    ["role"] = "system",
                    ["content"] = "You are a skill compiler for Bloqz Pilot / Primavera P6 desktop automation. Output only valid skill JSON.",
                },
                new JsonObject { ["role"] = "user", ["content"] = userPrompt },
            },
        };
        if (temperature is double t) body["temperature"] = t;

        using var req = new HttpRequestMessage(HttpMethod.Post, baseUrl + "/chat/completions");
        if (!string.IsNullOrWhiteSpace(apiKey))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        req.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");

        using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        var payload = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            // Retry once without temperature if the model rejected it.
            if (temperature is not null &&
                payload.Contains("temperature", StringComparison.OrdinalIgnoreCase))
                return await SendOpenAiAsync(baseUrl, apiKey, model, userPrompt, null, ct).ConfigureAwait(false);
            throw new InvalidOperationException($"HTTP {(int)resp.StatusCode}: {Truncate(payload, 300)}");
        }

        using var doc = JsonDocument.Parse(payload);
        var content = doc.RootElement
            .GetProperty("choices")[0]
            .GetProperty("message")
            .GetProperty("content")
            .GetString();
        if (string.IsNullOrWhiteSpace(content))
            throw new InvalidOperationException("Empty model content.");
        return content;
    }

    private async Task<string> CompleteAnthropicAsync(ProviderProfile profile, string apiKey, string userPrompt, CancellationToken ct, string? modelOverride = null)
    {
        var baseUrl = string.IsNullOrWhiteSpace(profile.BaseUrl) ? "https://api.anthropic.com" : profile.BaseUrl.Trim().TrimEnd('/');
        var model = !string.IsNullOrWhiteSpace(modelOverride)
            ? modelOverride.Trim()
            : (string.IsNullOrWhiteSpace(profile.Model) ? "claude-sonnet-4-20250514" : profile.Model);
        var body = new JsonObject
        {
            ["model"] = model,
            ["max_tokens"] = 4096,
            ["system"] = "You are a skill compiler for Bloqz Pilot / Primavera P6 desktop automation. Output only valid skill JSON.",
            ["messages"] = new JsonArray
            {
                new JsonObject { ["role"] = "user", ["content"] = userPrompt },
            },
        };
        // Only send temperature when the profile sets one (some Claude configs reject it with thinking).
        if (profile.Temperature is double temp) body["temperature"] = temp;

        using var req = new HttpRequestMessage(HttpMethod.Post, baseUrl + "/v1/messages");
        req.Headers.TryAddWithoutValidation("x-api-key", apiKey);
        req.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
        req.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");

        using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        var payload = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            if (profile.Temperature is not null &&
                payload.Contains("temperature", StringComparison.OrdinalIgnoreCase))
            {
                var retryProfile = new ProviderProfile
                {
                    Kind = profile.Kind,
                    Model = model,
                    BaseUrl = profile.BaseUrl,
                    Temperature = null,
                };
                return await CompleteAnthropicAsync(retryProfile, apiKey, userPrompt, ct, model).ConfigureAwait(false);
            }
            throw new InvalidOperationException($"HTTP {(int)resp.StatusCode}: {Truncate(payload, 300)}");
        }

        using var doc = JsonDocument.Parse(payload);
        var parts = doc.RootElement.GetProperty("content");
        var sb = new StringBuilder();
        foreach (var part in parts.EnumerateArray())
        {
            if (part.TryGetProperty("type", out var partType) && partType.GetString() == "text")
                sb.Append(part.GetProperty("text").GetString());
        }
        var content = sb.ToString();
        if (string.IsNullOrWhiteSpace(content))
            throw new InvalidOperationException("Empty Anthropic content.");
        return content;
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "…";
}
