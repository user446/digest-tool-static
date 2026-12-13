using System.Net;
using System.Net.Http.Json;
using DigestTool.Application;
using DigestTool.Core;
using DigestTool.Core.Networking;
using DigestTool.Intelligence;
using DigestTool.Storage;

namespace DigestTool.Tests;

internal sealed class TestData : IDisposable
{
    public const string Template = """
        curl https://openrouter.ai/api/v1/chat/completions \
          -H 'Authorization: Bearer $OPENROUTER_API_KEY' \
          -H 'Content-Type: application/json' \
          -d '{
            "model": "fixture:free",
            "max_tokens": 2048,
            "temperature": 0.25,
            "messages": [
              { "role": "system", "content": "{{instructions}}" },
              { "role": "user", "content": "{{evidence}}" }
            ]
          }'
        """;

    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("digest-tests-");
    private readonly List<HttpClient> _clients = [];
    public string Folder => _directory.FullName;
    public TestClock Clock { get; } = new();
    public List<string> Log { get; } = [];
    public string? RequestBody { get; private set; }
    public JsonArchive Store => new(_directory.FullName);
    public DigestRun Runner => new(Store, Clock, Log.Add);

    public DigestSettings Settings { get; } = new(
        [],
        Enum.GetValues<SourceKind>().ToDictionary(kind => kind, _ => new SourceSettings(Enabled: true)),
        ["Butcher Hero"],
        [
            new(IgnoreField.Domain, "multicastgames.com"),
            new(IgnoreField.Account, "multicast-games", SourceKind.Reddit)
        ]);

    public ContentItem Item(string id, string text = "An independent guide to fighting bosses.")
    {
        return new(SourceKind.Web, id, MaterialKind.Guide, $"https://fan.example/{id}",
            "Butcher Hero guide", text, ContentBasis.Excerpt, "Writer", null, null, Clock.GetUtcNow());
    }

    public Collection Collect(params ContentItem[] items)
    {
        return new(Settings, [new FixtureSource(new(SourceState.Checked, items))], Log.Add, true);
    }

    public ProviderHttp Provider(Func<HttpRequestMessage, HttpResponseMessage> reply)
    {
        var client = new HttpClient(new CommunicationHandler(new FixtureHandler(this, reply), Log.Add));
        _clients.Add(client);
        return new(client, Clock);
    }

    public IDigestEditor Editor(Func<HttpRequestMessage, HttpResponseMessage> reply, int size = 8)
    {
        return new OpenRouterEditor(Provider(reply), OpenRouterRequest.Parse(Template), new("test.curl", size),
            "Test editor", "test-only-token", Clock);
    }

    public static HttpResponseMessage Summary(string id = "1")
    {
        var json = $$"""
            {
              "cards": [
                {
                  "topic": "tower",
                  "title": "Как пройти башню",
                  "summary": "Игрок сравнивает два способа.",
                  "evidenceIds": ["{{id}}"],
                  "claims": [
                    {
                      "kind": "opinion",
                      "text": "Второй способ быстрее.",
                      "evidenceIds": ["{{id}}"]
                    }
                  ]
                }
              ],
              "skippedIds": []
            }
            """;
        return new(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new
            {
                model = "fixture:free",
                choices = new[] { new { finish_reason = "stop", message = new { content = json } } },
                usage = new { prompt_tokens = 67, completion_tokens = 14 }
            })
        };
    }

    public void Dispose()
    {
        foreach (var client in _clients)
        {
            client.Dispose();
        }

        _directory.Delete(recursive: true);
    }

    private sealed class FixtureHandler(TestData data, Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Content != null)
            {
                data.RequestBody = await request.Content.ReadAsStringAsync(cancellationToken);
            }

            return reply(request);
        }
    }
}

internal sealed class FixtureSource(SourceResult result) : IContentSource
{
    public SourceKind Kind => SourceKind.Web;

    public Task<SourceResult> CollectAsync(SourceContext context, CancellationToken cancellationToken)
    {
        return Task.FromResult(result);
    }
}

internal sealed class TestClock : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2026, 12, 13, 6, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => Now;
}
