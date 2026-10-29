using A2AOrch.Card;

namespace A2AOrch.Core;

/// <summary>
/// Compatibility semantics shared by every matcher policy — the *hard* constraints between a
/// step's requirements and a card (architecture §6.1 ② filter column). Policies may layer their
/// own extra constraints, but the semantics defined here are canonical.
/// </summary>
public static class StepCompatibility
{
    public static AgentSkill? MatchingSkill(AgentCard card, TaskStep step) =>
        card.Skills?.FirstOrDefault(skill =>
            string.Equals(skill.Id, step.RequiredSkillId, StringComparison.Ordinal));

    public static bool IsCompatible(AgentCard card, AgentSkill skill, TaskStep step) =>
        ModesCompatible(card, skill, step)
        && ProtocolCompatible(card, step)
        && AuthSatisfiable(card, step);

    /// <summary>Per-skill modes override card defaults (spec AgentSkill.inputModes / outputModes).</summary>
    public static bool ModesCompatible(AgentCard card, AgentSkill skill, TaskStep step)
    {
        var offeredInputs = skill.InputModes ?? card.DefaultInputModes;
        var offeredOutputs = skill.OutputModes ?? card.DefaultOutputModes;

        return Satisfies(offeredInputs, step.RequiresInputModes)
            && Satisfies(offeredOutputs, step.RequiresOutputModes);
    }

    public static bool ProtocolCompatible(AgentCard card, TaskStep step)
    {
        if (step.RequiredProtocolVersion is null)
        {
            return true;
        }

        return string.Equals(card.ProtocolVersion, step.RequiredProtocolVersion, StringComparison.Ordinal)
            || card.AdditionalInterfaces?.Any(binding =>
                   string.Equals(binding.ProtocolVersion, step.RequiredProtocolVersion, StringComparison.Ordinal)) is true;
    }

    /// <summary>
    /// OpenAPI-style security semantics (spec §8.5.3): each entry of card.Security is one OR-list
    /// of scheme names; the requirement is satisfiable when <em>some</em> declared scheme's type
    /// is among the step's supported types. Cards without requirements pass.
    /// </summary>
    public static bool AuthSatisfiable(AgentCard card, TaskStep step)
    {
        if (step.SupportedAuthSchemes is null)
        {
            return true; // per-scheme feasibility belongs to the Negotiator; step opted out
        }

        if (card.Security is not { Count: > 0 })
        {
            return true;
        }

        foreach (var requirement in card.Security)
        {
            if (RequirementSatisfiable(requirement, card.SecuritySchemes, step.SupportedAuthSchemes))
            {
                return true;
            }
        }

        return false;

        static bool RequirementSatisfiable(
            IReadOnlyDictionary<string, IReadOnlyList<string>> requirement,
            IReadOnlyDictionary<string, SecurityScheme>? schemes,
            IReadOnlyList<string> supportedTypes)
        {
            foreach (var schemeName in requirement.Keys)
            {
                if (schemes?.TryGetValue(schemeName, out var scheme) is true
                    && supportedTypes.Any(type => StringComparer.OrdinalIgnoreCase.Equals(type, scheme.Type)))
                {
                    return true;
                }
            }

            return false;
        }
    }

    private static bool Satisfies(IReadOnlyList<string>? offered, IReadOnlyList<string>? required)
    {
        if (required is not { Count: > 0 })
        {
            return true;
        }

        if (offered is null or { Count: 0 })
        {
            return false;
        }

        return required.All(need =>
            offered.Any(have => StringComparer.OrdinalIgnoreCase.Equals(have, need)));
    }
}
