using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using LongAnimation.Core.Json;
using LongAnimation.Core.Models;
using LongAnimation.Core.Studio;
using LongAnimation.Tests.TestSupport;
using LongAnimation.Web;

namespace LongAnimation.Tests.Web;

public sealed class WebUiTests
{
    [Fact]
    public async Task ShutdownEndpoint_StopsTheWebServer()
    {
        using var studio = CreateStudio(TestData.CleanStory());
        await using var web = await WebHarness.StartAsync(studio.Root);

        using var response = await web.Client.PostAsync("/api/shutdown", null);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        await web.WaitForExitAsync();
    }

    [Fact]
    public async Task BrowserApi_ValidatesAndCreatesPrompts_AndRejectsUntrustedRequests()
    {
        using var studio = CreateStudio(TestData.CleanStory());
        await using var web = await WebHarness.StartAsync(studio.Root);

        var home = await web.Client.GetStringAsync("/");
        Assert.Contains("Long Animation Studio", home);
        Assert.Contains("app.js", home);
        var listing = await web.Client.GetFromJsonAsync<StoryListing>("/api/stories");
        var entry = Assert.Single(Assert.IsType<StoryListing>(listing).Stories);
        Assert.Equal(Path.Combine("stories", "ep01", "story.json"), entry.Path);
        Assert.False(entry.HasPrompts);
        Assert.False(entry.HasTimeline);

        using var anonymous = new HttpClient { BaseAddress = web.Client.BaseAddress };
        Assert.Equal(HttpStatusCode.Forbidden, (await anonymous.GetAsync("/api/stories")).StatusCode);
        using var crossSite = new HttpRequestMessage(HttpMethod.Get, "/api/session");
        crossSite.Headers.Add("Sec-Fetch-Site", "cross-site");
        Assert.Equal(HttpStatusCode.Forbidden, (await anonymous.SendAsync(crossSite)).StatusCode);
        using var badHost = new HttpRequestMessage(HttpMethod.Get, "/api/session");
        badHost.Headers.Host = "outside.invalid:" + web.Client.BaseAddress!.Port;
        Assert.Equal(HttpStatusCode.Forbidden, (await anonymous.SendAsync(badHost)).StatusCode);

        var traversal = await web.Client.PostAsJsonAsync("/api/jobs", new JobRequest("prompts", "..\\story.json"));
        Assert.Equal(HttpStatusCode.BadRequest, traversal.StatusCode);
        var missingTimeline = await web.Client.PostAsJsonAsync("/api/jobs", new JobRequest("render", entry.Path));
        Assert.Equal(HttpStatusCode.BadRequest, missingTimeline.StatusCode);
        var invalidPreset = await web.Client.PostAsJsonAsync("/api/jobs", new JobRequest("produce", entry.Path, Preset: "turbo"));
        Assert.Equal(HttpStatusCode.BadRequest, invalidPreset.StatusCode);
        var invalidCrf = await web.Client.PostAsJsonAsync("/api/jobs", new JobRequest("produce", entry.Path, Crf: 52));
        Assert.Equal(HttpStatusCode.BadRequest, invalidCrf.StatusCode);
        var invalidOutput = await web.Client.PostAsJsonAsync("/api/jobs", new JobRequest("produce", entry.Path, Output: "video.txt"));
        Assert.Equal(HttpStatusCode.BadRequest, invalidOutput.StatusCode);

        var studioValidation = await web.RunAsync(new JobRequest("validate-studio", null));
        Assert.Equal("succeeded", studioValidation.Status);
        Assert.Contains("0 lỗi", studioValidation.Log);
        var validation = await web.RunAsync(new JobRequest("validate-story", entry.Path));
        Assert.Equal("succeeded", validation.Status);
        Assert.Contains("0 lỗi", validation.Log);
        var reference = studio.Temp.Combine("characters/long/refs/front.png");
        File.Delete(reference);
        var missingReference = await web.RunAsync(new JobRequest("validate-story", entry.Path));
        Assert.Equal("failed", missingReference.Status);
        Assert.Contains("FILE_MISSING", missingReference.Log);
        var uncheckedValidation = await web.RunAsync(new JobRequest("validate-story", entry.Path, NoFileCheck: true));
        Assert.Equal("succeeded", uncheckedValidation.Status);
        studio.Temp.WriteBytes("characters/long/refs/front.png", [0x89, 0x50, 0x4e, 0x47]);
        var prompts = await web.RunAsync(new JobRequest("prompts", entry.Path));
        Assert.Equal("succeeded", prompts.Status);
        Assert.Contains("5 ảnh cần vẽ, 1 dòng thoại cần thu", prompts.Log);
        Assert.True(File.Exists(studio.Temp.Combine("stories/ep01/prompts.md")));
        var promptText = await web.Client.GetStringAsync("/api/prompts?story=" + Uri.EscapeDataString(entry.Path));
        Assert.Contains("s01", promptText);
        var refreshed = await web.Client.GetFromJsonAsync<StoryListing>("/api/stories");
        Assert.True(Assert.Single(Assert.IsType<StoryListing>(refreshed).Stories).HasPrompts);

        studio.Temp.WriteText("stories/ep01/story.json", "{ broken json");
        var failed = await web.RunAsync(new JobRequest("prompts", entry.Path));
        Assert.Equal("failed", failed.Status);
        Assert.Equal(1, failed.ExitCode);
        Assert.Contains("JSON_PARSE", failed.Log);
    }

    [FfmpegFact]
    public async Task BrowserApi_ComposesAndProducesVideo_WhilePreservingManualImages()
    {
        var scenes = new[]
        {
            TestData.Scene("s01", Beat.Hook, 2) with { BackgroundId = "plain", Characters = [TestData.OnScreen("happy", "holding_cup")] },
            TestData.Scene("s02", Beat.Development, 2) with { BackgroundId = "plain", Characters = [TestData.OnScreen("happy", "holding_cup")] },
            TestData.Scene("s03", Beat.Cta, 2) with { BackgroundId = "plain", Characters = [TestData.OnScreen("happy", "holding_cup")] },
        };
        var story = TestData.Story(scenes) with { Format = new StoryFormat { AspectRatio = "9:16", TargetDurationSec = 6 } };
        var brand = TestData.Brand();
        using var studio = CreateStudio(story, brand with { Video = brand.Video with { MinDurationSec = 5 } });
        var brandPath = Path.Combine(RepoPaths.Studio, "brand", "fonts");
        File.Copy(Path.Combine(brandPath, "BeVietnamPro-ExtraBold.ttf"), studio.Temp.Combine("brand/fonts/caption.ttf"), true);
        File.Copy(Path.Combine(brandPath, "BeVietnamPro-Black.ttf"), studio.Temp.Combine("brand/fonts/title.ttf"), true);
        File.Copy(Path.Combine(brandPath, "BeVietnamPro-SemiBold.ttf"), studio.Temp.Combine("brand/fonts/body.ttf"), true);
        var sprite = Path.Combine(RepoPaths.Studio, "visuals", "characters", "long", "poses", "holding_cup.png");
        var spriteTarget = studio.Temp.Combine("visuals/characters/long/poses/holding_cup.png");
        Directory.CreateDirectory(Path.GetDirectoryName(spriteTarget)!);
        File.Copy(sprite, spriteTarget);
        var manualImage = studio.Temp.Combine("stories/ep01/assets/images/s01.png");
        Directory.CreateDirectory(Path.GetDirectoryName(manualImage)!);
        File.Copy(sprite, manualImage);
        await using var web = await WebHarness.StartAsync(studio.Root);

        var result = await web.RunAsync(new JobRequest("produce", Path.Combine("stories", "ep01", "story.json"), Preset: "ultrafast", Compose: true));

        Assert.Equal("succeeded", result.Status);
        Assert.True(result.HasVideo);
        Assert.Contains("BUILD_COMPOSE_APPROXIMATION", result.Log);
        Assert.False(File.Exists(studio.Temp.Combine("stories/ep01/assets/composites/s01.png")));
        Assert.True(File.Exists(studio.Temp.Combine("stories/ep01/assets/composites/s02.png")));
        Assert.True(File.Exists(studio.Temp.Combine("stories/ep01/assets/composites/s03.png")));
        Assert.True(File.Exists(studio.Temp.Combine("stories/ep01/output/test-story.mp4")));
    }

    [FfmpegFact]
    public async Task BrowserApi_BuildsRendersProducesAndCancels()
    {
        var brand = TestData.Brand();
        var story = TestData.Story(
            TestData.Scene("s01", Beat.Hook, 2.5, TestData.Line("Chào bạn.")),
            TestData.Scene("s02", Beat.Punchline, 3) with { Sfx = [new SceneSfx { Id = "pop", AtSec = 0.4 }] },
            TestData.Scene("s03", Beat.Cta, 2.5))
            with { Format = new StoryFormat { AspectRatio = "9:16", TargetDurationSec = 8 } };
        using var studio = CreateStudio(story, brand with { Video = brand.Video with { MinDurationSec = 5 } });
        var brandPath = Path.Combine(RepoPaths.Studio, "brand");
        File.Copy(Path.Combine(brandPath, "fonts", "BeVietnamPro-ExtraBold.ttf"), studio.Temp.Combine("brand/fonts/caption.ttf"), true);
        File.Copy(Path.Combine(brandPath, "fonts", "BeVietnamPro-Black.ttf"), studio.Temp.Combine("brand/fonts/title.ttf"), true);
        File.Copy(Path.Combine(brandPath, "fonts", "BeVietnamPro-SemiBold.ttf"), studio.Temp.Combine("brand/fonts/body.ttf"), true);
        File.Copy(Path.Combine(brandPath, "audio", "sfx", "pop.wav"), studio.Temp.Combine("brand/audio/sfx/pop.wav"), true);
        await MediaFactory.ToneAsync(studio.Temp.Combine("stories/ep01/assets/voice/s01-1.wav"), 1.6);
        await MediaFactory.ToneAsync(studio.Temp.Combine("stories/ep01/bed.wav"), 1);
        await using var web = await WebHarness.StartAsync(studio.Root);
        var path = Path.Combine("stories", "ep01", "story.json");

        var noVisuals = await web.RunAsync(new JobRequest("build-timeline", path));
        Assert.Equal("failed", noVisuals.Status);
        Assert.Contains("BUILD_MISSING_VISUAL", noVisuals.Log);
        var build = await web.RunAsync(new JobRequest("build-timeline", path, Placeholders: true, Music: "bed.wav"));
        Assert.Equal("succeeded", build.Status);
        Assert.Contains("Placeholder:", build.Log);
        Assert.True(File.Exists(studio.Temp.Combine("stories/ep01/timeline.json")));
        Assert.Contains("assets/music/bed.wav", File.ReadAllText(studio.Temp.Combine("stories/ep01/timeline.json")));

        var render = await web.RunAsync(new JobRequest("render", path, Output: "renders/custom.mp4", Preset: "ultrafast", KeepWork: true));
        Assert.Equal("succeeded", render.Status);
        Assert.True(render.HasVideo);
        Assert.True(File.Exists(studio.Temp.Combine("stories/ep01/renders/custom.mp4")));
        Assert.True(Directory.Exists(studio.Temp.Combine("stories/ep01/renders/.work-" + story.Id)));
        Assert.Contains("Đã xuất", render.Log);
        using var rangeRequest = new HttpRequestMessage(HttpMethod.Get, $"/api/jobs/{render.Id}/video?token={web.Token}");
        rangeRequest.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 99);
        using var range = await web.Client.SendAsync(rangeRequest);
        Assert.Equal(HttpStatusCode.PartialContent, range.StatusCode);
        Assert.Equal(100, (await range.Content.ReadAsByteArrayAsync()).Length);
        Assert.Equal(HttpStatusCode.Forbidden, (await web.Client.GetAsync($"/api/jobs/{render.Id}/video")).StatusCode);

        var produce = await web.RunAsync(new JobRequest("produce", path, Placeholders: true, Preset: "ultrafast"));
        Assert.Equal("succeeded", produce.Status);
        Assert.True(produce.HasVideo);
        Assert.True(File.Exists(studio.Temp.Combine("stories/ep01/output/" + story.Id + ".mp4")));
        Assert.Equal(HttpStatusCode.OK, (await web.Client.GetAsync($"/api/jobs/{produce.Id}/video?token={web.Token}")).StatusCode);
        Assert.Contains("Đã xuất", produce.Log);

        var started = await web.StartJobAsync(new JobRequest("produce", path, Placeholders: true, Output: "renders/cancel.mp4", Preset: "ultrafast"));
        var conflict = await web.Client.PostAsJsonAsync("/api/jobs", new JobRequest("prompts", path));
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        var cancellation = await web.Client.PostAsync($"/api/jobs/{started.Id}/cancel", null);
        Assert.Equal(HttpStatusCode.Accepted, cancellation.StatusCode);
        var cancelled = await web.WaitAsync(started.Id);
        Assert.Equal("cancelled", cancelled.Status);
        Assert.Contains("Đã hủy", cancelled.Log);
        Assert.False(File.Exists(studio.Temp.Combine("stories/ep01/renders/cancel.mp4")));
    }

    private static StudioFixture CreateStudio(Story story, Brand? brand = null)
    {
        var studio = StudioFixture.Create(brand);
        studio.Temp.WriteBytes("characters/long/refs/front.png", [0x89, 0x50, 0x4e, 0x47]);
        StudioJson.WriteFile(studio.Temp.Combine("stories/ep01/story.json"), story);
        return studio;
    }

    private sealed record StoryListing(string Root, IReadOnlyList<StoryEntry> Stories);
}

internal sealed class WebHarness : IAsyncDisposable
{
    private readonly Process _process;
    private readonly StringBuilder _output = new();

    private WebHarness(Process process, HttpClient client) => (_process, Client) = (process, client);
    public HttpClient Client { get; }
    public string Token { get; private set; } = "";

    public static async Task<WebHarness> StartAsync(string studio)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        var executable = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "LongAnimation.Web.exe" : "LongAnimation.Web");
        var info = new ProcessStartInfo(executable)
        {
            WorkingDirectory = Path.Combine(RepoPaths.Root, "src", "LongAnimation.Web"),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        info.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        info.ArgumentList.Add("--studio");
        info.ArgumentList.Add(studio);
        info.ArgumentList.Add("--port");
        info.ArgumentList.Add(port.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var process = Process.Start(info) ?? throw new InvalidOperationException("Không khởi động được web UI.");
        var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}"), Timeout = TimeSpan.FromSeconds(5) };
        var web = new WebHarness(process, client);
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) lock (web._output) web._output.AppendLine(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (web._output) web._output.AppendLine(e.Data); };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            for (var attempt = 0; attempt < 100; attempt++)
            {
                if (process.HasExited) break;
                try
                {
                    var session = await client.GetFromJsonAsync<Session>("/api/session");
                    if (session is not null)
                    {
                        web.Token = session.Token;
                        client.DefaultRequestHeaders.Add("X-Longanim-Token", web.Token);
                        return web;
                    }
                }
                catch (HttpRequestException) { }
                await Task.Delay(100);
            }

            lock (web._output) throw new InvalidOperationException("Web UI did not start: " + web._output);
        }
        catch
        {
            await web.DisposeAsync();
            throw;
        }
    }

    public async Task<JobSnapshot> StartJobAsync(JobRequest request)
    {
        using var response = await Client.PostAsJsonAsync("/api/jobs", request);
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Accepted, content);
        return System.Text.Json.JsonSerializer.Deserialize<JobSnapshot>(content, System.Text.Json.JsonSerializerOptions.Web)!;
    }

    public async Task<JobSnapshot> RunAsync(JobRequest request) => await WaitAsync((await StartJobAsync(request)).Id);

    public async Task<JobSnapshot> WaitAsync(Guid id)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        while (true)
        {
            var job = await Client.GetFromJsonAsync<JobSnapshot>($"/api/jobs/{id}", timeout.Token);
            Assert.NotNull(job);
            if (job.Status != "running") return job;
            await Task.Delay(200, timeout.Token);
        }
    }

    public async Task WaitForExitAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await _process.WaitForExitAsync(timeout.Token);
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        if (!_process.HasExited)
        {
            _process.Kill(entireProcessTree: true);
            await _process.WaitForExitAsync();
        }

        _process.Dispose();
    }

    private sealed record Session(string Token);
}
