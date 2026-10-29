namespace A2AOrch.Core;

/// <summary>
/// One unit of work the Planner wants done, described in *requirement* terms only —
/// the orchestrator names skills, never agents (principle P3: selection is policy, not code).
/// </summary>
/// <param name="Id">Planner-local identity of the step (journaling key).</param>
/// <param name="RequiredSkillId">Exact skill id the agent must advertise.</param>
/// <param name="PreferredTags">Soft ranking input — never a hard filter (tags are advisory).</param>
/// <param name="RequiredProtocolVersion">Hard constraint on the card's protocol declaration.</param>
/// <param name="RequiresInputModes">Hard modality constraint (matched against skill or card defaults).</param>
/// <param name="RequiresOutputModes">Hard modality constraint (matched against skill or card defaults).</param>
/// <param name="SupportedAuthSchemes">Scheme types the SecurityBroker can satisfy; null = policy defers to the Negotiator.</param>
public sealed record TaskStep(
    string Id,
    string RequiredSkillId,
    IReadOnlyList<string>? PreferredTags = null,
    string? RequiredProtocolVersion = null,
    IReadOnlyList<string>? RequiresInputModes = null,
    IReadOnlyList<string>? RequiresOutputModes = null,
    IReadOnlyList<string>? SupportedAuthSchemes = null);
