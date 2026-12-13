namespace DigestTool.Core.Networking;

public static class PublicWebAddress
{
    private static readonly string[] ApiOnlyDomains =
    [
        "reddit.com", "redd.it", "redditmedia.com", "redditstatic.com", "x.com", "twitter.com", "t.co",
        "youtube.com", "youtube-nocookie.com", "youtu.be", "ytimg.com"
    ];

    public static bool TryParse(string? url, out Uri uri)
    {
        if (!TrySourceLink(url, out uri))
        {
            return false;
        }

        var host = uri.IdnHost.TrimEnd('.');
        return !ApiOnlyDomains.Any(domain => IsDomain(host, domain));
    }

    public static bool TrySourceLink(string? url, out Uri uri)
    {
        if (ContentText.TryHttpUrl(url, out var candidate) && candidate.IsDefaultPort &&
            candidate.HostNameType == UriHostNameType.Dns && candidate.IdnHost.Contains('.') &&
            !HasCredentialParameter(candidate))
        {
            uri = candidate;
            return true;
        }

        uri = null!;
        return false;
    }

    private static bool HasCredentialParameter(Uri uri)
    {
        var fields = (uri.Query + "&" + uri.Fragment).Split(['?', '#', '&', ';']);
        foreach (var field in fields)
        {
            var name = Uri.UnescapeDataString(field.Split('=', 2)[0]).Replace("-", "_").ToLowerInvariant();
            if (name is "key" or "apikey" or "api_key" or "token" or "password" or "client_secret"
                or "auth" or "authorization" or "signature" or "sig" or "code" ||
                name.EndsWith("_token", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsDomain(string host, string domain)
    {
        return host.Equals(domain, StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase);
    }
}
