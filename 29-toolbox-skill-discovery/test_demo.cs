#!/usr/bin/env dotnet
#:property TargetFramework=net10.0
#:property StartupObject=ToolboxTests
#:package Azure.Identity@1.17.1
#:include demo.cs

using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

public static class ToolboxTests
{
    const string Uri = "skill://workshop-brief/SKILL.md";
    const string Reference = "skill://workshop-brief/references/checklist.md";
    static int passed;
    static void Check(bool value, string message = "Assertion failed")
    {
        if (!value) throw new Exception(message);
    }
    static async Task Reject(Func<Task> action, string? contains = null)
    {
        try { await action(); }
        catch (Exception ex) when (contains is null || ex.Message.Contains(contains, StringComparison.Ordinal)) { return; }
        throw new Exception($"Expected failure: {contains}");
    }
    static JsonObject Resource(string uri = Uri, string? description = "A briefing skill") =>
        new() { ["uri"] = uri, ["name"] = "workshop-brief", ["description"] = description };
    static Dictionary<string, JsonObject> Resources() => new() { [Uri] = Resource() };
    static JsonObject Page(JsonArray? resources = null, string? cursor = null) =>
        new() { ["resources"] = resources ?? new JsonArray(), ["nextCursor"] = cursor };
    static JsonObject Call(string uri, string name = "read_skill") => new()
    {
        ["id"] = "resp-1", ["status"] = "completed",
        ["output"] = new JsonArray(new JsonObject { ["type"] = "function_call", ["name"] = name,
            ["arguments"] = new JsonObject { ["uri"] = uri }.ToJsonString(), ["call_id"] = "call-1" })
    };
    static JsonObject Final(string? text = null) => new()
    {
        ["id"] = "resp-1", ["status"] = "completed",
        ["output"] = new JsonArray(new JsonObject { ["type"] = "message", ["content"] = new JsonArray(
            new JsonObject { ["type"] = "output_text", ["text"] = text ?? ToolboxDemo.Cases[0].Expected }) })
    };
    static JsonObject Body(string uri, string text) => new()
    {
        ["contents"] = new JsonArray(new JsonObject { ["uri"] = uri, ["text"] = text })
    };
    static string SkillBody => "BRIEF-29\nRead [the workshop checklist](references/checklist.md)";
    static async Task Test(string name, Func<Task> test)
    {
        var output = Console.Out;
        using var capture = new StringWriter();
        Console.SetOut(capture);
        try { await test(); }
        catch { Console.SetOut(output); Console.WriteLine(capture); throw; }
        finally { Console.SetOut(output); }
        Console.WriteLine($"PASS {name}"); passed++;
    }

    public static async Task<int> Main()
    {
        await Test("CLI help and invalid arguments never enter authentication/live boundary", async () =>
        {
            int calls = 0;
            Task Live(ToolboxDemo.Options _) { calls++; throw new Exception("LIVE MUST NOT RUN"); }
            Check(await ToolboxDemo.Run(["--help"], Live, _ => null) == 0);
            foreach (string[] args in new string[][] { [], ["--unknown"], ["--deployment"], ["--project-endpoint", "http://bad"],
                ["--project-endpoint", "https://x", "--deployment="], ["--project-endpoint", "https://x?secret=y"],
                ["--project-endpoint", "https://user:password@x"], ["--deployment", "--bad"] })
                Check(await ToolboxDemo.Run(args, Live, _ => null) == 2);
            Check(calls == 0);
            var options = ToolboxDemo.Parse([], key => key == "FOUNDRY_PROJECT_ENDPOINT" ? "https://x/" : null)!;
            Check(options.Endpoint == "https://x" && options.Deployment == "gpt-4.1-mini");
            Check(ToolboxDemo.Parse(["--deployment=custom"], key => key == "FOUNDRY_PROJECT_ENDPOINT" ? "https://x" : null)!.Deployment == "custom");
        });
        await Test("real skill ZIP packages pin names without modifying source", () =>
        {
            foreach (var test in ToolboxDemo.Cases)
            {
                string path = Path.Combine(ToolboxDemo.Here(), "skills", test.Slug, "SKILL.md");
                string before = File.ReadAllText(path);
                using var zip = new ZipArchive(new MemoryStream(ToolboxDemo.PackageSkill(test.Slug, test.Slug + "-unique")));
                Check(zip.Entries.Count == (test.Slug == "workshop-brief" ? 2 : 1));
                using var reader = new StreamReader(zip.GetEntry("SKILL.md")!.Open());
                string body = reader.ReadToEnd();
                Check(body.Contains($"name: {test.Slug}-unique\n") && File.ReadAllText(path) == before);
            }
            return Task.CompletedTask;
        });
        await Test("metadata-only discovery paginates and rejects missing/duplicate/loop/budget", async () =>
        {
            int pages = 0;
            var result = await ToolboxDemo.Discover((method, p) =>
            {
                Check(method == "resources/list");
                if (pages++ == 0) { Check(p.Count == 0); return Task.FromResult(Page(new JsonArray(Resource(), Resource("skill://x/readme.txt")), "next")); }
                Check((string?)p["cursor"] == "next");
                return Task.FromResult(Page());
            });
            Check(result.Count == 1 && pages == 2);
            foreach (string variant in new[] { "empty", "duplicate", "description", "loop", "budget" })
            {
                int n = 0;
                await Reject(() => ToolboxDemo.Discover((_, _) =>
                {
                    n++;
                    return Task.FromResult(variant switch
                    {
                        "empty" => Page(),
                        "duplicate" => Page(new JsonArray(Resource()), n == 1 ? "next" : null),
                        "description" => Page(new JsonArray(Resource(description: null))),
                        "loop" => Page(cursor: "same"),
                        _ => Page(cursor: n.ToString())
                    });
                }));
                Check(n <= 20);
            }
        });
        await Test("progressive disclosure and fresh-response wire contract", async () =>
        {
            for (int run = 0; run < 2; run++)
            {
                int turn = 0, reads = 0;
                await ToolboxDemo.RunCase((method, p) =>
                {
                    Check(method == "resources/read");
                    string uri = (string)p["uri"]!;
                    Check(uri == (reads++ == 0 ? Uri : Reference));
                    return Task.FromResult(Body(uri, uri == Uri ? SkillBody : "CHECKLIST-29"));
                }, request =>
                {
                    Check(request["instructions"] is not null);
                    Check(!((string)request["instructions"]!).Contains("BRIEF-29"));
                    Check((bool?)request["parallel_tool_calls"] == false);
                    var values = request["tools"]![0]!["parameters"]!["properties"]!["uri"]!["enum"]!.AsArray();
                    Check(values.Count == 1 && (string?)values[0] == (turn == 0 ? Uri : Reference));
                    if (turn == 0) Check(!request.ContainsKey("previous_response_id"));
                    else
                    {
                        Check((string?)request["previous_response_id"] == "resp-1");
                        string body = (string)request["input"]![0]!["output"]!;
                        Check(body.Contains(turn == 1 ? "BRIEF-29" : "CHECKLIST-29"));
                        if (turn == 1) Check(!body.Contains("CHECKLIST-29"));
                    }
                    return Task.FromResult(turn++ switch { 0 => Call(Uri), 1 => Call(Reference), _ => Final() });
                }, "model", Resources(), ToolboxDemo.Cases[0]);
                Check(turn == 3 && reads == 2);
            }
        });
        await Test("instruction-only skills do not load supplementary bodies", async () =>
        {
            int turn = 0, reads = 0;
            await ToolboxDemo.RunCase((_, _) => { reads++; return Task.FromResult(Body(Uri, "TRIAGE-29")); },
                _ => Task.FromResult(turn++ == 0 ? Call(Uri) : Final(ToolboxDemo.Cases[1].Expected)),
                "model", Resources(), ToolboxDemo.Cases[1]);
            Check(reads == 1);
        });
        await Test("rejects forged text, arbitrary/traversal/repeated reads and malformed calls", async () =>
        {
            foreach (string variant in new[] { "no-read", "unknown", "traversal", "repeated", "wrong-name", "multi",
                "args", "blob", "source", "empty", "large", "wrong-skill", "wrong-reference", "wrong-output", "incomplete", "service" })
            {
                int turn = 0;
                await Reject(() => ToolboxDemo.RunCase((_, p) =>
                {
                    string uri = (string)p["uri"]!;
                    JsonObject result = Body(uri, uri == Uri ? SkillBody : "CHECKLIST-29");
                    switch (variant)
                    {
                        case "blob": result["contents"]![0]!.AsObject().Remove("text"); result["contents"]![0]!["blob"] = "YQ=="; break;
                        case "source": result["contents"]![0]!["uri"] = "skill://foreign/SKILL.md"; break;
                        case "empty": result = Body(uri, " "); break;
                        case "large": result = Body(uri, new string('é', 16001)); break;
                        case "wrong-skill": result = Body(uri, "SUMMARY-29"); break;
                        case "wrong-reference": if (uri == Reference) result = Body(uri, "WRONG"); break;
                    }
                    return Task.FromResult(result);
                }, _ =>
                {
                    int n = turn++;
                    JsonObject response = n switch { 0 => Call(Uri), 1 => Call(Reference), _ => Final() };
                    if (variant == "service") throw new IOException("service unavailable");
                    if (variant == "no-read") response = Final();
                    if (variant == "unknown") response = Call("skill://unknown/SKILL.md");
                    if (variant == "traversal" && n == 1) response = Call("skill://workshop-brief/../secret.md");
                    if (variant == "repeated") response = Call(Uri);
                    if (variant == "wrong-name") response = Call(Uri, "tools/call");
                    if (variant == "multi") response["output"]!.AsArray().Add(Call(Uri)["output"]![0]!.DeepClone());
                    if (variant == "args") response["output"]![0]!["arguments"] = """{"uri":"x","extra":1}""";
                    if (variant == "wrong-output" && n == 2) response = Final("{}");
                    if (variant == "incomplete") response["status"] = "incomplete";
                    return Task.FromResult(response);
                }, "model", Resources(), ToolboxDemo.Cases[0]));
            }
        });
        await Test("real REST plus Streamable HTTP MCP JSON/SSE, session headers and lifecycle", async () =>
        {
            var handler = new Workflow();
            using var http = new HttpClient(handler);
            var api = new ToolboxRest(http, "https://offline.invalid/api/projects/p", () => Task.FromResult("offline-token"));
            await ToolboxDemo.Demonstrate(api, "model");
            Check(handler.Uploads == 3 && handler.Reads == 4 && handler.Responses == 7 && handler.McpDeleted);
            Check(handler.Deletes.Count == 4 && handler.Deletes[0].Contains("/toolboxes/") &&
                handler.Deletes.Skip(1).All(x => x.Contains("/skills/")));
        });
        await Test("creation and MCP failures clean known resources in reverse order", async () =>
        {
            foreach (int fail in new[] { 1, 2, 4, 5 })
            {
                var handler = new Workflow { FailCreation = fail };
                using var http = new HttpClient(handler);
                await Reject(() => ToolboxDemo.Demonstrate(new ToolboxRest(http, "https://offline.invalid/api/projects/p",
                    () => Task.FromResult("offline-token")), "model"));
                Check(handler.Deletes.Count == Math.Min(fail - 1, 4));
                if (fail == 5) Check(handler.Deletes[0].Contains("/toolboxes/"));
            }
        });
        await Test("cleanup attempts every deletion and preserves primary failures", async () =>
        {
            List<int> order = [];
            var stack = new Stack<(string, Func<Task>)>();
            for (int i = 0; i < 3; i++)
            {
                int n = i;
                stack.Push((i.ToString(), () => { order.Add(n); throw new IOException("delete failed"); }));
            }
            await Reject(() => ToolboxDemo.Cleanup(stack, null), "Cleanup incomplete");
            Check(order.SequenceEqual(new[] { 2, 1, 0 }));
            stack.Push(("test", () => throw new IOException("delete failed")));
            await ToolboxDemo.Cleanup(stack, new IOException("primary"));
        });
        await Test("MCP rejects JSON-RPC errors, bad IDs and unsupported protocol", async () =>
        {
            foreach (string variant in new[] { "error", "id", "protocol", "sse-end" })
            {
                using var http = new HttpClient(new Callback(async request =>
                {
                    var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync())!;
                    JsonObject reply = new() { ["jsonrpc"] = "2.0", ["id"] = body["id"]!.DeepClone(),
                        ["result"] = new JsonObject { ["protocolVersion"] = "unsupported" } };
                    if (variant == "error") reply["error"] = new JsonObject { ["code"] = -32601, ["message"] = "unsupported" };
                    if (variant == "id") reply["id"] = 999;
                    return variant == "sse-end"
                        ? new(HttpStatusCode.OK) { Content = new StringContent(": ping\n\n", Encoding.UTF8, "text/event-stream") }
                        : Json(reply);
                }));
                var mcp = new ToolboxMcp(new ToolboxRest(http, "https://offline.invalid", () => Task.FromResult("token")), "mcp");
                await Reject(() => mcp.Initialize());
            }
        });
        Console.WriteLine($"All {passed} offline test groups passed; no authentication or live operations.");
        return 0;
    }
    static HttpResponseMessage Json(JsonObject value) => new(HttpStatusCode.OK)
        { Content = new StringContent(value.ToJsonString(), Encoding.UTF8, "application/json") };
    sealed class Callback(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => send(request);
    }
    sealed class Workflow : HttpMessageHandler
    {
        public int Uploads, Reads, Responses, FailCreation;
        int creates, turn, caseIndex;
        public bool McpDeleted;
        public List<string> Deletes = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Check(request.Headers.Authorization?.ToString() == "Bearer offline-token");
            string path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Delete)
            {
                if (path.EndsWith("/mcp")) McpDeleted = true;
                else Deletes.Add(path);
                return new(HttpStatusCode.NoContent);
            }
            if (path.Contains("/skills/"))
            {
                Check(request.RequestUri.Query == "?api-version=v1" && request.Headers.GetValues("Foundry-Features").Single() == "Skills=V1Preview");
                if (++creates == FailCreation) throw new IOException("upload failed");
                var form = (MultipartFormDataContent)request.Content!;
                Check(form.Single().Headers.ContentDisposition!.Name!.Trim('"') == "files");
                using var zip = new ZipArchive(new MemoryStream(await form.Single().ReadAsByteArrayAsync(ct)));
                Check(zip.GetEntry("SKILL.md") is not null);
                Uploads++;
                return Json(new() { ["version"] = Uploads.ToString() });
            }
            var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!.AsObject();
            if (path.EndsWith("/versions"))
            {
                if (++creates == FailCreation) throw new IOException("toolbox failed");
                Check(body["tools"]!.AsArray().Count == 0);
                Check(body["skills"]!.AsArray().Select(x => (string)x!["version"]!).SequenceEqual(new[] { "1", "2", "3" }));
                Check(body["skills"]!.AsArray().All(x => (string?)x!["type"] == "skill_reference"));
                return Json(new() { ["version"] = "7" });
            }
            if (path.EndsWith("/mcp"))
            {
                string method = (string)body["method"]!;
                if (method == "initialize")
                {
                    if (++creates == FailCreation) throw new IOException("MCP failed");
                    var initialized = Json(new() { ["jsonrpc"] = "2.0", ["id"] = body["id"]!.DeepClone(),
                        ["result"] = new JsonObject { ["protocolVersion"] = "2025-06-18", ["capabilities"] = new JsonObject { ["resources"] = new JsonObject() } } });
                    initialized.Headers.Add("Mcp-Session-Id", "session-test");
                    return initialized;
                }
                Check(request.Headers.GetValues("Mcp-Session-Id").Single() == "session-test");
                Check(request.Headers.GetValues("MCP-Protocol-Version").Single() == "2025-06-18");
                if (method == "notifications/initialized") return new(HttpStatusCode.Accepted);
                JsonObject result;
                if (method == "resources/list")
                {
                    Check(Reads == 0);
                    result = Page(new JsonArray(ToolboxDemo.Cases.Select(x => (JsonNode)new JsonObject
                        { ["uri"] = $"skill://{x.Slug}/SKILL.md", ["name"] = x.Slug, ["description"] = x.Prompt }).ToArray()));
                }
                else
                {
                    Check(method == "resources/read");
                    Reads++;
                    string uri = (string)body["params"]!["uri"]!;
                    result = Body(uri, uri == Uri ? SkillBody : uri == Reference ? "CHECKLIST-29" :
                        uri.Contains("support-triage") ? "TRIAGE-29" : "SUMMARY-29");
                }
                var reply = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = body["id"]!.DeepClone(), ["result"] = result };
                // Include an SSE notification and a multiline JSON response.
                string data = "data: " + reply.ToJsonString(new() { WriteIndented = true }).Replace("\n", "\ndata: ") + "\n\n";
                return new(HttpStatusCode.OK) { Content = new StringContent("data: {\"jsonrpc\":\"2.0\",\"method\":\"notifications/progress\"}\n\n" + data,
                    Encoding.UTF8, "text/event-stream") };
            }
            Check(path.EndsWith("/openai/v1/responses"));
            Responses++;
            if (turn == 0) Check(!body.ContainsKey("previous_response_id"));
            else Check((string?)body["previous_response_id"] == "resp-1");
            var test = ToolboxDemo.Cases[caseIndex];
            JsonObject response;
            if (turn == 0) response = Call($"skill://{test.Slug}/SKILL.md");
            else if (caseIndex == 0 && turn == 1) response = Call(Reference);
            else { response = Final(test.Expected); caseIndex++; turn = -1; }
            turn++;
            return Json(response);
        }
    }
}
