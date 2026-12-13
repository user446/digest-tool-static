using System.Net;
using DigestTool.Application;
using DigestTool.Core;
using DigestTool.Intelligence;
using DigestTool.Sources.Reddit;
using DigestTool.Sources.Twitter;
using DigestTool.Sources.YouTube;

namespace DigestTool.Tests;

public sealed class ConnectorTests
{
    [Fact]
    public void CurlTemplateCannotChangeTheDestinationOrSupplyCredentialsOrAnotherModel()
    {
        var template = TestData.Template;
        string[] invalid =
        [
            template.Replace("openrouter.ai", "another.example"),
            template.Replace("$OPENROUTER_API_KEY", "literal-private-token"),
            template.Replace("fixture:free", "fixture"),
            template.Replace("{{evidence}}", "other input"),
            template.Replace("\"max_tokens\"", "\"model\": \"another:free\", \"max_tokens\""),
            template.Replace("\"max_tokens\"", "\"models\": [\"other\"], \"max_tokens\""),
            template.Replace("-d ", "--data @private.json -d "),
            template + " | another-command"
        ];
        foreach (var command in invalid)
        {
            var error = Assert.Throws<InvalidDataException>(() => OpenRouterRequest.Parse(command));
            Assert.DoesNotContain("literal-private-token", error.Message);
        }
    }

    [Fact]
    public async Task AccessCheckReadsOnlyKeyMetadataAndLogsOnlyTheHostAndStatus()
    {
        using var data = new TestData();
        var provider = data.Provider(request =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("https://openrouter.ai/api/v1/key", request.RequestUri?.AbsoluteUri);
            Assert.Equal("test-token", request.Headers.Authorization?.Parameter);
            Assert.Null(request.Content);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {"data":{"label":"private-label","free_model_daily_requests":{"remaining":31}}}
                    """)
            };
        });
        var editor = new OpenRouterEditor(provider, OpenRouterRequest.Parse(TestData.Template),
            new("test.curl", 1), "Test", "test-token", data.Clock);
        Assert.Equal(31, await editor.CheckAccessAsync(CancellationToken.None));
        Assert.Collection(data.Log,
            start => Assert.Equal("[HTTP] GET openrouter.ai · sending", start),
            end => Assert.Matches(@"^\[HTTP\] GET openrouter\.ai · 200 OK · \d+ ms$", end));
    }

    [Fact]
    public async Task SimulatedSocialSearchesFindIndependentItemsAndExcludeStudioPost()
    {
        using var data = new TestData();
        var provider = data.Provider(Reply);
        IContentSource[] sources =
        [
            new RedditSource(provider, () => "client", () => "refresh"),
            new XSource(provider, () => "access"),
            new YouTubeSource(provider, () => "video")
        ];
        var collection = new Collection(data.Settings, sources, data.Log.Add, true);
        var archive = await data.Runner.ExecuteAsync(collection, null);
        Assert.True(archive.Report.Complete());
        Assert.DoesNotContain(archive.Pending, item => item.Author == "multicast-games");
        Assert.DoesNotContain(archive.Pending, item => item.ExternalId == "t3_thread");
        Assert.Contains(archive.Pending, item => item.Source == SourceKind.Reddit && item.Material == MaterialKind.Reply);
        Assert.Contains(archive.Pending, item => item.Source == SourceKind.X && item.Author == "tester");
        Assert.Contains(archive.Pending, item => item.Source == SourceKind.YouTube && item.Basis == ContentBasis.Description);
        archive.Prune(data.Clock.Now.AddDays(31), new HashSet<string>());
        Assert.Empty(archive.Pending);
    }

    private static HttpResponseMessage Reply(HttpRequestMessage request)
    {
        var address = request.RequestUri!;
        var exchange = address.AbsolutePath == "/api/v1/access_token";
        Assert.Equal(exchange ? HttpMethod.Post : HttpMethod.Get, request.Method);
        if (address.Host == "www.googleapis.com")
        {
            Assert.Equal("video", Assert.Single(request.Headers.GetValues("x-goog-api-key")));
        }
        else
        {
            Assert.Equal(exchange ? "Basic" : "Bearer", request.Headers.Authorization?.Scheme);
        }

        var body = address.AbsolutePath switch
        {
            "/api/v1/access_token" => """{"access_token": "read-only"}""",
            "/search" => Reddit,
            "/comments/thread" => Replies,
            "/2/tweets/search/recent" => Tweets,
            "/youtube/v3/search" => Videos,
            _ => throw new InvalidOperationException("Unexpected source request.")
        };
        return new(HttpStatusCode.OK) { Content = new StringContent(body) };
    }

    private const string Reddit = """
        {
          "data": {
            "children": [
              {
                "data": {
                  "name": "t3_thread",
                  "created_utc": 1796083200,
                  "title": "Butcher Hero clearing routes",
                  "permalink": "/r/game/comments/thread/",
                  "selftext": "Which way is faster?",
                  "author": "reader"
                }
              },
              {
                "data": {
                  "name": "t3_update",
                  "title": "Butcher Hero official update",
                  "permalink": "/r/game/comments/update/",
                  "author": "multicast-games"
                }
              }
            ]
          }
        }
        """;

    private const string Replies = """
        [
          {},
          {
            "data": {
              "children": [
                {
                  "kind": "t1",
                  "data": {
                    "name": "t1_reply",
                    "author": "fan",
                    "permalink": "/r/game/comments/thread/comment/reply/",
                    "body": "Skipping the second island saves one minute."
                  }
                }
              ]
            }
          }
        ]
        """;

    private const string Tweets = """
        {
          "meta": { "result_count": 1 },
          "includes": { "users": [ { "id": "1", "username": "tester" } ] },
          "data": [
            {
              "id": "12",
              "author_id": "1",
              "text": "Butcher Hero has a new route around the third island."
            }
          ]
        }
        """;

    private const string Videos = """
        {
          "items": [
            {
              "id": { "videoId": "123" },
              "snippet": {
                "channelTitle": "Fan",
                "title": "Butcher Hero",
                "description": "A video guide to the first island."
              }
            }
          ]
        }
        """;
}
