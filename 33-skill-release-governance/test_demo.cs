#:package Azure.Identity@1.17.2
#:property TargetFramework=net10.0
#:property DefineConstants=DEMO_TESTS
#:include demo.cs

using System.Net;
using System.IO.Compression;
using System.Text.Json.Nodes;
using Azure.Core;

Check(ReleaseDemo.ParseBody("---\r\nname: test\r\n---\r\ninstructions\r\n") == "instructions", "CRLF frontmatter");
Check(ReleaseDemo.Text(JsonNode.Parse("""{"output":[{"content":[{"type":"output_text","text":"{"},{"type":"output_text","text":"}"}]},{"content":[{"type":"output_text","text":"extra"}]}]}""")!.AsObject()) == "{}extra", "all text parts");
foreach (var arguments in new[] { new[] { "--regresion" }, new[] { "--deployment" }, new[] { "--deployment", "--regression" } })
{
    var rejected = false;
    try { ReleaseDemo.Parse(arguments); } catch (ArgumentException) { rejected = true; }
    Check(rejected, "parser rejects malformed arguments independent of environment");
    Check(await ReleaseDemo.Run(arguments) == 2, "bad CLI rejected before auth");
}
foreach (var scenario in new[] { "normal", "regression", "post-promotion-failure", "extra-output" })
{
    var handler = new ReleaseHandler(scenario);
    using var http = new HttpClient(handler);
    try
    {
        await ReleaseDemo.Run(scenario == "regression"
            ? ["--project-endpoint", "https://offline.invalid", "--regression"]
            : ["--project-endpoint", "https://offline.invalid"], http, new OfflineCredential());
        Check(scenario == "normal", "failure scenario was accepted");
    }
    catch (Exception error) when (scenario != "normal" && error is InvalidOperationException or HttpRequestException or System.Text.Json.JsonException) { }
    Check(handler.Events[^2] == "default:7" && handler.Events[^1] == "delete-skill", "restore before skill cleanup");
    Check(handler.AgentDeletes == handler.AgentCreates, "every consumer agent cleaned up");
    if (scenario == "normal")
    {
        Check(handler.Downloads.SequenceEqual(new[] { "7", "7", "8", "8", "8", "7", "7", "7" }), "pinned and floating versions");
        Check(handler.Events.IndexOf("default:8") > handler.Events.IndexOf("response:8:advanced"), "both candidate gates precede promotion");
    }
    if (scenario is "regression" or "extra-output")
        Check(!handler.Events.Contains("default:8"), "bad candidate never promoted");
}
Console.WriteLine("PASS: CRLF, complete output, CLI, candidate gates, pinned isolation, promotion, rollback and failure cleanup.");

static void Check(bool condition, string label) { if (!condition) throw new Exception(label); }
sealed class OfflineCredential : TokenCredential
{
    public override AccessToken GetToken(TokenRequestContext context, CancellationToken cancellationToken) => new("offline", DateTimeOffset.MaxValue);
    public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext context, CancellationToken cancellationToken) => ValueTask.FromResult(GetToken(context, cancellationToken));
}
sealed class ReleaseHandler(string scenario) : HttpMessageHandler
{
    public List<string> Events { get; } = [];
    public List<string> Downloads { get; } = [];
    public int AgentCreates { get; private set; }
    public int AgentDeletes { get; private set; }
    readonly Dictionary<string, string> bodies = [];
    readonly Dictionary<string, string> agents = [];
    string active = "7";
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;
        var body = request.Content is null ? null : JsonNode.Parse(await request.Content.ReadAsStringAsync(cancellationToken))!.AsObject();
        JsonObject value = new();
        if (path.Contains("/skills/") && path.EndsWith("/versions") && request.Method == HttpMethod.Post)
        {
            var version = (7 + bodies.Count).ToString();
            bodies[version] = (string)body!["inline_content"]!["instructions"]!;
            Events.Add("create:" + version);
            value["version"] = version;
        }
        else if (path.EndsWith("/content"))
        {
            var version = path.Split('/')[^2];
            Downloads.Add(version);
            using var buffer = new MemoryStream();
            using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true))
            using (var writer = new StreamWriter(zip.CreateEntry("SKILL.md").Open()))
                writer.Write(bodies[version]);
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(buffer.ToArray()) };
        }
        else if (path.Contains("/skills/") && request.Method == HttpMethod.Post)
        {
            active = (string)body!["default_version"]!;
            Events.Add("default:" + active);
        }
        else if (path.Contains("/skills/") && request.Method == HttpMethod.Delete) Events.Add("delete-skill");
        else if (path.Contains("/skills/")) value["default_version"] = active;
        else if (path.Contains("/agents/") && request.Method == HttpMethod.Post)
        {
            agents[path.Split('/')[^2]] = (string)body!["definition"]!["instructions"]!;
            AgentCreates++;
            value["version"] = "1";
        }
        else if (path.Contains("/agents/") && request.Method == HttpMethod.Delete) AgentDeletes++;
        else if (path.EndsWith("/responses"))
        {
            var instructions = agents[(string)body!["agent_reference"]!["name"]!];
            var version = instructions.Contains("PRICING-V2") ? "8" : "7";
            var workshop = ((string)body["input"]!).Contains("\"advanced\"") ? "advanced" : "intro";
            Events.Add($"response:{version}:{workshop}");
            if (scenario == "post-promotion-failure" && active == "8")
                return new(HttpStatusCode.ServiceUnavailable) { Content = new StringContent("inference unavailable") };
            var answer = new JsonObject
            {
                ["workshop"] = workshop, ["unit_price"] = workshop == "advanced" ? 50 : instructions.Contains("USD 40") ? 40 : 25,
                ["currency"] = "USD", ["skill_code"] = version == "8" ? "PRICING-V2" : "PRICING-V1"
            }.ToJsonString();
            var parts = new JsonArray(new JsonObject { ["type"] = "output_text", ["text"] = answer });
            if (scenario == "extra-output" && version == "8") parts.Add((JsonNode)new JsonObject { ["type"] = "output_text", ["text"] = "extra" });
            value = new JsonObject { ["status"] = "completed", ["output"] = new JsonArray(new JsonObject { ["content"] = parts }) };
        }
        else throw new Exception("Unexpected offline request: " + request.Method + " " + path);
        return new(HttpStatusCode.OK) { Content = new StringContent(value.ToJsonString()) };
    }
}
