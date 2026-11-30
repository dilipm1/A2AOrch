namespace A2AOrch.Core;

/// <summary>
/// Per-candidate attempt budget (architecture §6.3): retry is policy, not code. The orchestrator
/// consults it after a failed dispatch against one candidate; only idempotent steps should be
/// granted retries. Exceptions on reconciliation of the CANDIDATE itself (trust, credentials)
/// are never retried — the Negotiator owns that exclusion.
/// </summary>
public interface IRetryPolicy
{
    /// <summary>Sends granted to ONE candidate. 1 = dispatch once, never re-send (default orchestrator posture).</summary>
    int MaxAttempts(TaskStep step);
}

/// <summary>Fixed budget for every step — the PoC's deterministic retry policy used in tests and demo.</summary>
public sealed class FixedRetryPolicy(int maxAttempts) : IRetryPolicy
{
    public FixedRetryPolicy() : this(1)
    {
    }

    public int MaxAttempts(TaskStep step)
    {
        if (maxAttempts < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxAttempts), maxAttempts, "At least one attempt is required.");
        }

        return maxAttempts;
    }
}
