using A2AOrch.Card;
using A2AOrch.Discovery;

namespace A2AOrch.Core;

/// <summary>
/// Orchestrator-side index of known agent cards (architecture §3): the population source the
/// Matcher ranks against. Fed by any <see cref="IAgentCardResolver"/> (config seeds at startup,
/// well-known refresh, curated registry later) and itself implements
/// <see cref="IAgentCardResolver"/>, so the same boundary contract holds everywhere (P1).
/// Entries are semantically indexed by skill id/tag; HTTP freshness/revalidation stays with the
/// discovery mechanisms — this is an index, not a cache.
/// </summary>
public sealed class CapabilityRegistry(IAgentCardResolver? sourceResolver = null) : IAgentCardResolver
{
    private readonly IAgentCardResolver? _source = sourceResolver;
    private readonly Dictionary<string, AgentCard> _cards = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _bySkillId = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _byTag = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();

    /// <summary>Fulfills registration from the source resolver. Registration failures throw loudly.</summary>
    public async Task RegisterAsync(AgentCardRef reference, CancellationToken cancellationToken = default)
    {
        if (_source is null)
        {
            throw new InvalidOperationException("This registry has no source resolver; use Upsert.");
        }

        var card = await _source.ResolveAsync(reference, cancellationToken).ConfigureAwait(false)
                   ?? throw new InvalidOperationException($"No card available for ref '{reference.Value}'.");

        Upsert(reference.Value, card);
    }

    public void Upsert(string key, AgentCard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        lock (_gate)
        {
            _cards[key] = card;
            RebuildIndexesLocked();
        }
    }

    public bool Remove(string key)
    {
        lock (_gate)
        {
            var removed = _cards.Remove(key);
            if (removed)
            {
                RebuildIndexesLocked();
            }

            return removed;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _cards.Clear();
            RebuildIndexesLocked();
        }
    }

    /// <summary>
    /// Refetches a card through the source resolver and replaces the entry. A null result keeps
    /// the stored entry untouched — removal decisions belong to policy, not to a flaky refresh.
    /// </summary>
    public async Task<AgentCard?> RefreshAsync(AgentCardRef reference, CancellationToken cancellationToken = default)
    {
        if (_source is null)
        {
            throw new InvalidOperationException("No source resolver configured — refresh unavailable.");
        }

        var card = await _source.ResolveAsync(reference, cancellationToken).ConfigureAwait(false);
        if (card is not null)
        {
            Upsert(reference.Value, card);
        }

        return card;
    }

    public IReadOnlyList<AgentCard> CardsWithSkill(string skillId)
    {
        lock (_gate)
        {
            return _bySkillId.TryGetValue(skillId, out var keys)
                ? keys.Select(_cards.GetValueOrDefault).OfType<AgentCard>().ToList()
                : [];
        }
    }

    public IReadOnlyList<AgentCard> CardsWithTag(string tag)
    {
        lock (_gate)
        {
            return _byTag.TryGetValue(tag, out var keys)
                ? keys.Select(_cards.GetValueOrDefault).OfType<AgentCard>().ToList()
                : [];
        }
    }

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _cards.Count;
            }
        }
    }

    public Task<AgentCard?> ResolveAsync(AgentCardRef reference, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            return Task.FromResult(
                _cards.TryGetValue(reference.Value, out var card) ? card : null);
        }
    }

    public Task<IReadOnlyList<AgentCard>> ListAsync(CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<AgentCard>>(
                _cards.OrderBy(static pair => pair.Key, StringComparer.Ordinal)
                      .Select(static pair => pair.Value)
                      .ToList());
        }
    }

    private void RebuildIndexesLocked()
    {
        _bySkillId.Clear();
        _byTag.Clear();

        foreach (var (key, card) in _cards)
        {
            foreach (var skill in card.Skills ?? [])
            {
                if (!_bySkillId.TryGetValue(skill.Id, out var skillKeys))
                {
                    skillKeys = [];
                    _bySkillId[skill.Id] = skillKeys;
                }
                skillKeys.Add(key);

                foreach (var tag in skill.Tags ?? [])
                {
                    if (!_byTag.TryGetValue(tag, out var tagKeys))
                    {
                        tagKeys = [];
                        _byTag[tag] = tagKeys;
                    }
                    tagKeys.Add(key);
                }
            }
        }
    }
}
