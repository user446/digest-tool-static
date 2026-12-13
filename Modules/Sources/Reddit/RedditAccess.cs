using System.Net.Http.Headers;
using System.Text;
using DigestTool.Core;
using DigestTool.Core.Networking;

namespace DigestTool.Sources.Reddit;

internal static class RedditAccess
{
    public static async Task<string> GetAsync(
        ProviderHttp http,
        Func<string?> clientId,
        Func<string?> refreshToken,
        CancellationToken cancellationToken)
    {
        var id = SourceSupport.Required(clientId());
        var refresh = SourceSupport.Required(refreshToken());
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://www.reddit.com/api/v1/access_token");
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes(id + ":")));
        request.Headers.UserAgent.ParseAdd(SourceSupport.UserAgent);
        request.Content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refresh
        });

        using var response = await http.ReadJsonAsync(request, cancellationToken);
        var token = response.RootElement.String("access_token");
        if (token.Length == 0)
        {
            throw new IntegrationException(ConnectionState.Rejected);
        }

        return token;
    }
}
