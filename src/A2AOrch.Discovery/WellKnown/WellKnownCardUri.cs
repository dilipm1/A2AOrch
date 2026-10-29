namespace A2AOrch.Discovery.WellKnown;

/// <summary>
/// Builds the well-known card URL per spec §8.2/§8.3:
/// an absolute http(s) base URL becomes <c>{base}/.well-known/agent-card.json</c>;
/// an already-complete well-known URL passes through unchanged.
/// </summary>
public static class WellKnownCardUri
{
    private const string WellKnownPath = "/.well-known/agent-card.json";

    public static Uri From(string baseOrCardUrl)
    {
        if (!Uri.TryCreate(baseOrCardUrl, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https"))
        {
            throw new ArgumentException(
                $"Agent card reference must be an absolute http(s) URL, got: '{baseOrCardUrl}'.");
        }

        var baseText = uri.ToString().TrimEnd('/');
        if (baseText.EndsWith("/.well-known/agent-card.json", StringComparison.OrdinalIgnoreCase))
        {
            return uri;
        }

        return new Uri(baseText + WellKnownPath);
    }
}
