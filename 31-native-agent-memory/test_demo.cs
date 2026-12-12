#!/usr/bin/env dotnet
#:property TargetFramework=net10.0
#:property PublishAot=false
#:property DefineConstants=OFFLINE_TESTS
#:package Azure.Identity@1.17.0
#:include demo.cs

using System.Runtime.InteropServices;
using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

return await MemoryTests.Run();

static class MemoryTests
{
    static int checks;
    static void Check(bool value) { checks++; if (!value) throw new Exception($"Assertion {checks} failed."); }
    static async Task Fails(Func<Task> action)
    {
        try { await action(); } catch { checks++; return; }
        throw new Exception("Expected failure.");
    }
    static readonly MemoryIdentity First = new("11111111-1111-1111-1111-111111111111", "22222222-2222-2222-2222-222222222222");
    static readonly MemoryIdentity Second = new(First.Tenant, "33333333-3333-3333-3333-333333333333");
    public static async Task<int> Run()
    {
        Check(RuntimeInformation.FrameworkDescription.StartsWith(".NET 10."));
        Check(First.Scope == new MemoryIdentity(First.Tenant.ToUpperInvariant(), First.User).Scope);
        Check(First.Scope != Second.Scope && First.Scope.Length == 70);
        using (var graph = new HttpClient(new GraphWire()))
            Check(await MemoryDemo.GraphIdentity(graph, "graph-only", First.Tenant) == First);
        await Fails(() => { MemoryDemo.ValidateIdentities(First, First); return Task.CompletedTask; });
        string directory = Path.Combine(Path.GetDirectoryName(SourceFile())!, ".offline-" + MemoryDemo.Id());
        string a = Path.Combine(directory, "first"), b = Path.Combine(directory, "second");
        string? previousConfig = Environment.GetEnvironmentVariable("AZURE_CONFIG_DIR");
        Directory.CreateDirectory(a);
        Directory.CreateDirectory(b);
        try
        {
            Environment.SetEnvironmentVariable("AZURE_CONFIG_DIR", a);
            var options = new MemoryOptions(false, true, First.Tenant, b, null, "chat", "emb");
            int calls = 0;
            var identities = await MemoryDemo.Preflight(options, (path, tenant) =>
            {
                calls++;
                Check(tenant == First.Tenant);
                return Task.FromResult(path == a ? First : Second);
            });
            Check(calls == 2 && identities.first == First && identities.second == Second);
            await Fails(() => MemoryDemo.Preflight(options, (_, _) => Task.FromResult(First)));
            await Fails(() => MemoryDemo.Preflight(options with { SecondConfig = a }, (_, _) => throw new Exception("No auth")));
        }
        finally
        {
            Environment.SetEnvironmentVariable("AZURE_CONFIG_DIR", previousConfig);
            Directory.Delete(directory, true);
        }
        foreach (var args in new[] { new[] { "--wat" }, new[] { "--tenant" }, new[] { "--preflight=1" },
            new[] { "--tenant", "invalid", "--preflight" }, new[] { "--deployment", "" } })
            Check(await MemoryDemo.MainAsync(args, _ => throw new Exception("Must never authenticate")) == 2);
        Check(await MemoryDemo.MainAsync(["--help"], _ => throw new Exception("Must never authenticate")) == 0);
        Check(MemoryDemo.Parse(["--preflight", "--tenant", First.Tenant, "--second-config", "cache"],
            _ => null).Preflight);
        foreach (var text in new[] { "{}", """{"coffee":"wrong"}""", """{"coffee":null,"extra":1}""", "bad" })
            await Fails(() => { MemoryDemo.CheckAnswer(text, null); return Task.CompletedTask; });
        MemoryDemo.CheckAnswer("""{"coffee":null}""", null);

        using (var wire = new MemoryWire())
        using (var http = new HttpClient(wire))
        {
            var api = Api(http);
            await MemoryDemo.Demonstrate(api, "chat", "emb", First, Second);
            Check(wire.Responses == 5 && wire.Conversations == 5 && wire.Updates == 2);
            Check(wire.Deletes.Count == 16 && wire.Memories.Count == 1);
            Check(wire.Calls.Count(c => c.Contains(":delete_scope")) == 1);
            Check(wire.Calls.Count(c => c.Contains("/updates/")) == 2);
        }
        foreach (string failure in new[] { "create", "model", "extract", "scope", "delete-scope", "response-delete" })
        {
            using var wire = new MemoryWire { Failure = failure };
            using var http = new HttpClient(wire);
            await Fails(() => MemoryDemo.Demonstrate(Api(http), "chat", "emb", First, Second));
            Check(wire.Deletes.Last().Contains("/memory_stores/"));
            if (failure == "response-delete")
            {
                Check(wire.Deletes.Any(p => p.Contains("/conversations/")));
                Check(wire.Deletes.Any(p => p.Contains("/agents/")));
            }
        }
        foreach (string failure in new[] { "foreign", "search-error", "leak" })
        {
            using var wire = new MemoryWire { Failure = failure };
            using var http = new HttpClient(wire);
            await Fails(() => MemoryDemo.WaitSearch(Api(http), "test", First, "own", "foreign", TimeSpan.Zero));
        }
        foreach (string failure in new[] { "failed", "superseded", "empty", "queued" })
        {
            using var wire = new MemoryWire { Failure = failure };
            using var http = new HttpClient(wire);
            await Fails(() => MemoryDemo.Extract(Api(http), "test", First, "seed", "seed",
                failure == "queued" ? TimeSpan.Zero : TimeSpan.FromSeconds(1)));
        }
        int attempted = 0;
        await Fails(async () =>
        {
            await using var cleanup = new MemoryCleanup();
            cleanup.Add("first", () => { attempted++; return Task.CompletedTask; });
            cleanup.Add("failure", () => throw new IOException());
            cleanup.Add("missing", () => throw new HttpRequestException("", null, HttpStatusCode.NotFound));
        });
        Check(attempted == 1);
        try
        {
            await MemoryCleanup.Run<bool>(cleanup =>
            {
                cleanup.Add("failed-delete", () => throw new IOException("cleanup"));
                throw new InvalidOperationException("primary");
            });
            throw new Exception("Expected chained failure");
        }
        catch (AggregateException e) { Check(e.InnerExceptions.Count == 2 && e.InnerExceptions[0].Message == "primary"); }
        Console.WriteLine($"PASS: {checks} offline assertions on {RuntimeInformation.FrameworkDescription}; no Azure calls.");
        return 0;
    }
    static MemoryApi Api(HttpClient http) => new(http,
        "https://offline.services.ai.azure.com/api/projects/test", () => Task.FromResult("offline-only"))
        { Delay = () => Task.CompletedTask };
    static string SourceFile([System.Runtime.CompilerServices.CallerFilePath] string file = "") => file;

    sealed class GraphWire : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Check(request.RequestUri!.AbsoluteUri == "https://graph.microsoft.com/v1.0/me?$select=id");
            Check(request.Headers.Authorization?.Parameter == "graph-only");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StringContent(MemoryDemo.Json(new { id = First.User }).ToJsonString()) });
        }
    }

    sealed class MemoryWire : HttpMessageHandler
    {
        public string Failure = "";
        public readonly Dictionary<string, string> Memories = [];
        public readonly List<string> Calls = [], Deletes = [];
        public int Responses, Conversations, Updates;
        string? recalled;
        string scope = "", seed = "";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            string path = req.RequestUri!.AbsolutePath.Replace("/api/projects/test", "");
            Calls.Add(req.Method + " " + path);
            Check(req.Headers.Authorization?.Parameter == "offline-only");
            if (path.StartsWith("/memory_stores"))
            {
                Check(req.RequestUri.Query.Contains("api-version=v1"));
                Check(req.Headers.GetValues("Foundry-Features").Single() == "MemoryStores=V1Preview");
            }
            JsonNode? b = req.Content is null ? null : JsonNode.Parse(await req.Content.ReadAsStringAsync(ct));
            object result = new { };
            HttpStatusCode status = HttpStatusCode.OK;
            if (req.Method == HttpMethod.Delete)
            {
                Deletes.Add(path);
                if (Failure == "response-delete" && path.Contains("/responses/")) status = HttpStatusCode.ServiceUnavailable;
                result = new { deleted = true };
            }
            else if (path == "/memory_stores")
            {
                Check(b!["definition"]!["options"]!["default_ttl_seconds"]!.GetValue<int>() == 86400);
                Check(b["definition"]!["embedding_model"]!.GetValue<string>() == "emb");
                if (Failure == "create") status = HttpStatusCode.ServiceUnavailable;
            }
            else if (path.EndsWith(":search_memories"))
            {
                string s = b!["scope"]!.GetValue<string>();
                Check(b["items"]![0]!["content"]!.GetValue<string>() == MemoryDemo.Question);
                if (Failure == "search-error") status = HttpStatusCode.Forbidden;
                var hits = new List<object>();
                if (Memories.TryGetValue(s, out string? text) || Failure is "foreign" or "leak")
                    hits.Add(new { memory_item = new { scope = Failure == "foreign" ? "wrong" : s, content = text ?? "foreign" } });
                result = new { memories = hits };
            }
            else if (path.EndsWith(":update_memories"))
            {
                Updates++;
                scope = b!["scope"]!.GetValue<string>();
                seed = b["items"]![0]!["content"]!.GetValue<string>();
                Check(b["update_delay"]!.GetValue<int>() == 0);
                Memories[scope] = seed;
                result = new { update_id = "u", status = "queued" };
                status = HttpStatusCode.Accepted;
            }
            else if (path.Contains("/updates/"))
            {
                result = new
                {
                    status = Failure is "failed" or "superseded" or "queued" ? Failure : "completed",
                    result = new
                    {
                        memory_operations = Failure is "empty" or "extract" ? Array.Empty<object>() :
                            new object[] { new { kind = "create", memory_item = new { scope, content = seed } } },
                        usage = new { total_tokens = 1 }
                    }
                };
            }
            else if (path.EndsWith(":delete_scope"))
            {
                if (Failure != "scope") Memories.Remove(b!["scope"]!.GetValue<string>());
                result = new { deleted = Failure != "delete-scope" };
                // A failed forget must stop promptly rather than wait 180s in the harness.
                if (Failure == "scope") status = HttpStatusCode.Forbidden;
            }
            else if (path.EndsWith("/items:list")) result = new { data = Array.Empty<object>() };
            else if (path.Contains("/agents/"))
            {
                Check(b!["definition"]!["tools"]!.AsArray().Count == 0);
                string instructions = b["definition"]!["instructions"]!.GetValue<string>();
                var match = Regex.Match(instructions, "(ORCHID|CEDAR)[A-F0-9]{10}");
                recalled = match.Success ? match.Value : null;
                result = new { name = "agent", version = "1" };
            }
            else if (path.EndsWith("/conversations"))
            {
                Conversations++;
                Check(b!.AsObject().Count == 0);
                result = new { id = "c" + Conversations };
            }
            else if (path.EndsWith("/responses"))
            {
                Responses++;
                Check(b!["previous_response_id"] is null && b["conversation"]!.GetValue<string>() == "c" + Conversations);
                Check(b["input"] is JsonValue);
                result = new
                {
                    id = "r" + Responses, status = Failure == "model" ? "failed" : "completed",
                    output = new[] { new { type = "message", content = new[] { new { type = "output_text", text = MemoryDemo.Json(new { coffee = recalled }).ToJsonString() } } } }
                };
            }
            else throw new Exception("Unexpected route " + path);
            return new HttpResponseMessage(status) { Content = new StringContent(MemoryDemo.Json(result).ToJsonString()) };
        }
    }
}
