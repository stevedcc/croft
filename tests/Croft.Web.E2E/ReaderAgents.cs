namespace Croft.Web.E2E;

/// <summary>User-agent strings for browser contexts that must count as readers.</summary>
public static class ReaderAgents
{
    /// <summary>Firefox on Linux, Mozilla's documented format; a reader to <c>ReaderAgent.IsReader</c>.</summary>
    public const string Firefox = "Mozilla/5.0 (X11; Linux x86_64; rv:133.0) Gecko/20100101 Firefox/133.0";
}
