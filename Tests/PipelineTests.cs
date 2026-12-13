using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using DigestTool.Application;
using DigestTool.Core;
using DigestTool.Core.Filtering;
using DigestTool.Intelligence;
using DigestTool.Presentation;
using DigestTool.Storage;

namespace DigestTool.Tests;

public sealed class PipelineTests
{
    [Fact]
    public async Task PromptSectionsReachTheEditorAndEnglishOnlySummariesCannotBePublished()
    {
        using var data = new TestData();
        var configuration = new ConfigurationFiles(data.Folder);
        var prompts = Path.Combine(data.Folder, "Prompts.json");
        JsonFiles.Write(Path.Combine(data.Folder, "OpenRouter.json"), new EditorSettings("test.curl", 1));
        JsonFiles.WriteText(Path.Combine(data.Folder, "Models", "test.curl"), TestData.Template);
        JsonFiles.Write(prompts, new
        {
            editor = new[] { "Edit the digest." },
            selection = new[] { "Skip duplicates." },
            summaries = new[] { "Write in Russian.", "Describe the new argument." },
            evidence = new[] { "Cite the supplied IDs." },
            response = new[] { "Return JSON." }
        });
        var (settings, prompt) = configuration.ReadEditor();
        var template = OpenRouterRequest.Parse(configuration.Models.Read(settings.Request));
        var editor = new OpenRouterEditor(data.Provider(_ => TestData.Summary()), template, settings,
            prompt, "test", data.Clock);
        var input = new EditorialInput([data.Item("one")], []);
        var result = await editor.SummarizeAsync(input, CancellationToken.None);
        using var request = JsonDocument.Parse(data.RequestBody!);
        Assert.Equal(2048, request.RootElement.GetProperty("max_tokens").GetInt32());
        Assert.Equal(0.25, request.RootElement.GetProperty("temperature").GetDouble());
        Assert.False(request.RootElement.GetProperty("stream").GetBoolean());
        Assert.True(request.RootElement.GetProperty("response_format").GetProperty("json_schema").GetProperty("strict").GetBoolean());
        var instruction = request.RootElement.GetProperty("messages")[0].GetProperty("content").GetString();
        Assert.Equal("Edit the digest.\n\nSkip duplicates.\n\nWrite in Russian.\nDescribe the new argument." +
            "\n\nCite the supplied IDs.\n\nReturn JSON.", instruction);

        var english = Assert.Single(result.Output.Cards) with { Summary = "English only." };
        Assert.Throws<IntegrationException>(() => CardValidation.Validate(input, new([english], []), result.Model));
        File.WriteAllText(prompts, File.ReadAllText(prompts).Replace("Write in Russian.", " "));
        Assert.Throws<InvalidDataException>(() => configuration.ReadEditor());
    }

    [Fact]
    public void OfficialPostMirrorAndBareLinkAreExcludedWhileReviewSurvives()
    {
        using var data = new TestData();
        var official = data.Item("patch", "Butcher Hero now has a new tower floor.") with
        {
            Url = "https://news.multicastgames.com/patch"
        };
        var mirror = data.Item("mirror", official.Text);
        var link = data.Item("link", "") with { OriginalUrl = official.Url, Basis = ContentBasis.TitleOnly };
        var review = data.Item("review", "Butcher Hero now has a new tower floor. I measured 40% more damage.") with
        {
            OriginalUrl = official.Url
        };

        var archive = new Archive();
        var results = new PublicationFilter(data.Settings).Select(archive, [mirror, official, link, review]);
        Assert.Equal([Decision.Mirror, Decision.Official, Decision.Repost, Decision.Accepted],
            results.Select(selection => selection.Decision));
        Assert.Equal(review, Assert.Single(archive.Pending));
    }

    [Fact]
    public async Task RepeatedCollectionAcrossRestartsConsumesOneRequestAndKeepsOneCard()
    {
        using var data = new TestData();
        var first = data.Item("one", "Read https://fan.example/review by @example_player");
        var alias = data.Item("two", "Different snippet for the same page") with { Url = first.Url + "?utm_source=x" };
        var calls = 0;
        var editor = data.Editor(request =>
        {
            Assert.Equal("https://openrouter.ai/api/v1/chat/completions", request.RequestUri?.AbsoluteUri);
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            calls++;
            return TestData.Summary();
        });

        await data.Runner.ExecuteAsync(data.Collect(first, alias), null);
        Assert.Single(data.Store.Load().Pending);
        Assert.Equal(0, calls);
        await data.Runner.ExecuteAsync(null, editor);
        var archive = await data.Runner.ExecuteAsync(data.Collect(first, alias), editor);

        Assert.Empty(archive.Pending);
        Assert.Single(Assert.Single(archive.Issues).Cards);
        Assert.Equal(1, calls);
        Assert.DoesNotContain("test-only-token", data.RequestBody);
        Assert.DoesNotContain("example_player", data.RequestBody);
        Assert.DoesNotContain("fan.example", data.RequestBody);
        Assert.Contains(data.Log, line => line.Contains("input tokens 67"));
        Assert.Contains("Новых публикаций нет", Preview.Live(archive));
        Assert.DoesNotContain("test-only-token", string.Join(" ", data.Log));

        var empty = await data.Runner.ExecuteAsync(null, editor);
        Assert.Contains("Очередь пуста", Preview.Live(empty));
        Assert.DoesNotContain("Новых публикаций нет", Preview.Live(empty));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task PendingOnlyRetrySendsTheSameBatchOnceAfter429()
    {
        using var data = new TestData();
        await data.Runner.ExecuteAsync(data.Collect(data.Item("pending")), null);
        var requests = new List<string>();
        var editor = data.Editor(_ =>
        {
            requests.Add(data.RequestBody!);
            if (requests.Count == 1)
            {
                return new HttpResponseMessage(HttpStatusCode.TooManyRequests)
                {
                    Headers = { RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(1)) }
                };
            }

            var saved = data.Store.Load();
            Assert.Single(saved.Pending);
            Assert.Equal(data.Clock.Now.AddSeconds(1), saved.Report.RetryAt);
            return TestData.Summary();
        });

        var result = await data.Runner.ExecuteAsync(null, editor, retry: true);
        Assert.Equal(2, requests.Count);
        Assert.Equal(requests[0], requests[1]);
        Assert.Empty(result.Pending);
        Assert.Single(Assert.Single(result.Issues).Cards);
        Assert.Null(result.Report.EditorError);
        Assert.Null(result.Report.RetryAt);
    }

    [Fact]
    public async Task RateLimitSurvivesRestartAndRetriesOnlyUnfinishedBatch()
    {
        using var data = new TestData();
        var editor = data.Editor(_ => TestData.Summary(), size: 1);
        var items = data.Collect(data.Item("one"), data.Item("two", "A different observation on weapons."));
        var first = await data.Runner.ExecuteAsync(items, editor);
        Assert.Single(first.Pending);
        data.Clock.Now = data.Clock.Now.AddDays(1);

        var limited = data.Editor(_ => new HttpResponseMessage(HttpStatusCode.TooManyRequests)
        {
            Headers = { RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMinutes(10)) },
            Content = new StringContent("Private provider response")
        });
        await data.Runner.ExecuteAsync(null, limited);
        var saved = data.Store.Load();
        Assert.Single(saved.Pending);
        Assert.Single(saved.Issues);
        Assert.Contains("429", saved.Report.EditorError);
        Assert.Contains("server retry time", saved.Report.EditorError);
        Assert.Equal(data.Clock.Now.AddMinutes(10), saved.Report.RetryAt);
        Assert.DoesNotContain("Private provider response", Preview.Live(saved));
        Assert.DoesNotContain("Новых публикаций нет", Preview.Live(saved));

        var deferred = await data.Runner.ExecuteAsync(items, data.Editor(_ => throw new InvalidOperationException()));
        Assert.Equal(saved.Report.EditorError, deferred.Report.EditorError);
        Assert.Contains("OpenRouter временно ограничил запросы", Preview.Live(deferred));
        Assert.DoesNotContain("Новых публикаций нет", Preview.Live(deferred));
        data.Clock.Now = data.Clock.Now.AddMinutes(11);
        var retry = await data.Runner.ExecuteAsync(null, editor);
        Assert.Equal(2, retry.Issues.Count);
        Assert.Equal([1, 2], retry.Issues.Select(issue => issue.Number));
        Assert.DoesNotContain("Новых публикаций нет", Preview.Live(retry));
        Assert.Empty(retry.Pending);
        Assert.Null(retry.Report.EditorError);
    }

    [Fact]
    public async Task UpstreamThrottleWithoutDeadlineUsesShortLocalPauseAndKeepsDetailsPrivate()
    {
        using var data = new TestData();
        var busy = data.Editor(_ => new HttpResponseMessage(HttpStatusCode.TooManyRequests)
        {
            Content = new StringContent("""
                {
                  "error": {
                    "code": 429,
                    "message": "Provider returned error",
                    "metadata": { "provider_code": 429, "raw": "sensitive response" }
                  }
                }
                """)
        });
        var archive = await data.Runner.ExecuteAsync(data.Collect(data.Item("one")), busy);
        Assert.Equal(data.Clock.Now.AddMinutes(1), archive.Report.RetryAt);
        Assert.Contains("Upstream provider", archive.Report.EditorError);
        Assert.Contains("local 60-second pause", archive.Report.EditorError);
        Assert.DoesNotContain("sensitive response", Preview.Live(archive));
        Assert.DoesNotContain("sensitive response", string.Join(" ", data.Log));

        using var body = JsonDocument.Parse(data.RequestBody!);
        var provider = body.RootElement.GetProperty("provider");
        Assert.True(provider.GetProperty("allow_fallbacks").GetBoolean());
        Assert.Equal("deny", provider.GetProperty("data_collection").GetString());
        Assert.Equal("fixture:free", body.RootElement.GetProperty("model").GetString());
        data.Clock.Now = data.Clock.Now.AddMinutes(1);
        var retry = await data.Runner.ExecuteAsync(null, data.Editor(_ => TestData.Summary()));
        Assert.Single(retry.Issues);
        Assert.Empty(retry.Pending);
    }

    [Fact]
    public async Task InventedReferenceRejectsEntireReplyAndRetainsQueue()
    {
        using var data = new TestData();
        var result = await data.Runner.ExecuteAsync(data.Collect(data.Item("one")),
            data.Editor(_ => TestData.Summary("99")));
        Assert.Contains("Unknown evidence", result.Report.EditorError);
        Assert.Empty(result.Issues);
        Assert.Single(data.Store.Load().Pending);
    }

    [Fact]
    public async Task FailedSourcePreservesIssueAndCannotProduceEmptySuccess()
    {
        using var data = new TestData();
        await data.Runner.ExecuteAsync(data.Collect(data.Item("one")), data.Editor(_ => TestData.Summary()));
        var unavailable = new FixtureSource(new(SourceState.Unavailable, [], Reason: "Timeout"));
        var failed = new Collection(data.Settings, [unavailable], data.Log.Add, false);
        var archive = await data.Runner.ExecuteAsync(failed, null);
        var html = Preview.Live(archive);
        Assert.Contains("Как пройти башню", html);
        Assert.Contains("Не удалось проверить", html);
        Assert.DoesNotContain("Timeout", html);
        Assert.DoesNotContain("Новых публикаций нет", html);
    }

    [Fact]
    public async Task NewReplyGetsPreviousContextAndRemovalInvalidatesEvidence()
    {
        using var data = new TestData();
        var thread = data.Item("thread") with
        {
            Source = SourceKind.Reddit,
            Material = MaterialKind.Discussion,
            ThreadId = "thread"
        };
        await data.Runner.ExecuteAsync(data.Collect(thread), data.Editor(_ => TestData.Summary()));
        var reply = data.Item("reply", "The boss takes less damage on this floor.") with
        {
            Source = SourceKind.Reddit,
            Material = MaterialKind.Reply,
            Title = "Another observation",
            ThreadId = "thread",
            ThreadUrl = thread.Url
        };

        var editor = data.Editor(_ => TestData.Summary());
        var archive = await data.Runner.ExecuteAsync(data.Collect(reply), editor);
        var card = Assert.Single(Assert.Single(archive.Issues).Cards);
        Assert.Equal(2, card.Evidence.Count);
        using var request = JsonDocument.Parse(data.RequestBody!);
        var body = request.RootElement.GetProperty("messages")[1].GetProperty("content").GetString();
        using var prompt = JsonDocument.Parse(body!);
        Assert.Single(prompt.RootElement.GetProperty("context").EnumerateArray());
        Assert.Contains("Вся ветка", Preview.Live(archive));

        archive.Prune(data.Clock.Now, new HashSet<string> { reply.Id });
        Assert.Empty(archive.Issues);
    }
}
