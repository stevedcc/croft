namespace Croft.Web.Security.Csp;

/// <summary>
/// Trusted Types for the static reading pages, the not-found page and the error page:
/// <c>require-trusted-types-for 'script'</c> with <c>trusted-types 'none'</c> (no policy may be
/// created, and no pass-through default policy exists), enforced. These documents load no
/// blazor.web.js, and the site's own scripts use no sink (post.js builds the highlighted DOM
/// itself). Interactive documents run blazor.web.js and MudBlazor and carry no Trusted Types policy.
/// </summary>
public sealed class TrustedTypesCspContributor : IDocumentCspContributor
{
    public void Contribute(HttpContext context, CspPolicy policy, CspPolicy reportOnlyPolicy, CspDocumentKind kind)
    {
        if (kind is not CspDocumentKind.Static)
        {
            return;
        }

        policy
            .Add("require-trusted-types-for", "'script'")
            .Add("trusted-types", "'none'");
    }

    public string? CacheKey(HttpContext context, CspDocumentKind kind) => "";
}
