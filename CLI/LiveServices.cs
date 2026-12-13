using System.Net;
using DigestTool.Application;
using DigestTool.Core;
using DigestTool.Core.Networking;
using DigestTool.Intelligence;
using DigestTool.Sources.Reddit;
using DigestTool.Sources.Twitter;
using DigestTool.Sources.Web;
using DigestTool.Sources.YouTube;
using DigestTool.Storage;

namespace DigestTool.CLI;

internal sealed class LiveServices(ConfigurationFiles configuration, ApiKeys keys) : IDisposable
{
    private readonly PublicWebClient _web = new(TimeProvider.System, Console.WriteLine);
    private readonly HttpClient _client = new(new CommunicationHandler(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.All
    }, Console.WriteLine)) { Timeout = TimeSpan.FromSeconds(75) };

    public Collection Collection(bool verbose)
    {
        var http = new ProviderHttp(_client, TimeProvider.System);
        var settings = configuration.ReadSources();
        var parser = new PublicationParser();
        var sources = new List<IContentSource>();
        foreach (var input in settings.Websites)
        {
            sources.Add(new WebSource(input, _web, parser));
        }

        sources.Add(new YouTubeSource(http, () => keys.Get("YOUTUBE_API_KEY")));
        sources.Add(new RedditSource(http, () => keys.Get("REDDIT_CLIENT_ID"), () => keys.Get("REDDIT_REFRESH_TOKEN")));
        sources.Add(new XSource(http, () => keys.Get("X_BEARER_TOKEN")));
        return new(settings, sources, Console.WriteLine, verbose);
    }

    public OpenRouterEditor Editor()
    {
        var (settings, prompt) = configuration.ReadEditor();
        var template = ModelCommands.Read(configuration.Models, settings.Request);
        var http = new ProviderHttp(_client, TimeProvider.System);
        return new OpenRouterEditor(http, template, settings, prompt, keys.Get("OPENROUTER_API_KEY"), TimeProvider.System);
    }

    public void Dispose()
    {
        _web.Dispose();
        _client.Dispose();
    }
}
