namespace Croft.Web.Analytics;

/// <summary>
/// The <c>Croft:Web:PageViews:*</c> settings, read once at startup.
/// </summary>
/// <param name="ExcludedAgentTokens">The operator's extra user-agent tokens: an agent that contains one
/// (case-insensitive) is not counted as a reader. They add to <see cref="ReaderAgent"/>'s built-in tokens
/// and never replace them. Trimmed; blank entries are dropped.</param>
internal sealed record PageViewOptions(IReadOnlyList<string> ExcludedAgentTokens)
{
    public const string SectionName = "Croft:Web:PageViews";

    /// <summary>Reads the section; an unset list is empty.</summary>
    public static PageViewOptions Read(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var raw = configuration.GetSection($"{SectionName}:ExcludedAgentTokens").Get<string?[]>() ?? [];
        return new([.. raw.Where(token => !string.IsNullOrWhiteSpace(token)).Select(token => token!.Trim())]);
    }
}
