#!/usr/bin/env dotnet
#:property TargetFramework=net10.0
#:package Azure.Identity@1.17.1

using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using Azure.Core;
using Azure.Identity;

public static class ToolboxDemo
{
    public static string Here([CallerFilePath] string file = "") => Path.GetDirectoryName(file)!;
    public record Options(string Endpoint, string Deployment);
    public record SkillCase(string Slug, string Prompt, string Expected);
    public static readonly SkillCase[] Cases =
    [
        new("workshop-brief", "Prepare a workshop briefing.",
            """{"kind":"brief","before":"Sign in with Azure CLI.","during":"Use synthetic data only.","after":"Delete the demo resource group.","skill_code":"BRIEF-29","reference_code":"CHECKLIST-29"}"""),
        new("support-triage", "Triage a synthetic support incident.",
            """{"kind":"triage","first":"Record the synthetic case ID.","next":"Collect the error text.","skill_code":"TRIAGE-29"}"""),
        new("incident-summary", "Summarize a resolved synthetic incident.",
            """{"kind":"summary","status":"Resolved in the synthetic exercise.","follow_up":"Record the lesson learned.","skill_code":"SUMMARY-29"}""")
    ];

    public static Options? Parse(string[] args, Func<string, string?> env)
    {
        string? endpoint = env("FOUNDRY_PROJECT_ENDPOINT");
        string deployment = env("AZURE_OPENAI_DEPLOYMENT") ?? "gpt-4.1-mini";
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] is "--help" or "-h") return null;
            string key = args[i], value;
            int equal = key.IndexOf('=');
            if (equal >= 0) { value = key[(equal + 1)..]; key = key[..equal]; }
            else
            {
                if (key is not ("--project-endpoint" or "--deployment") ||
                    ++i == args.Length || args[i].StartsWith("--"))
                    throw new ArgumentException($"Unknown argument or missing value: {key}");
                value = args[i];
            }
            switch (key)
            {
                case "--project-endpoint": endpoint = value; break;
                case "--deployment": deployment = value; break;
                default: throw new ArgumentException($"Unknown argument: {key}");
            }
        }
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            string.IsNullOrEmpty(uri.Host) || uri.UserInfo != "" || uri.Query != "" || uri.Fragment != "")
            throw new ArgumentException("Set FOUNDRY_PROJECT_ENDPOINT to the project's HTTPS projectEndpoint URL.");
        if (string.IsNullOrWhiteSpace(deployment)) throw new ArgumentException("--deployment must not be empty.");
        return new(endpoint!.TrimEnd('/'), deployment);
    }

    public static async Task<int> Run(string[] args, Func<Options, Task> live, Func<string, string?>? env = null)
    {
        Options? options;
        try { options = Parse(args, env ?? Environment.GetEnvironmentVariable); }
        catch (ArgumentException ex) { Console.Error.WriteLine(ex.Message); return 2; }
        if (options is null)
        {
            Console.WriteLine("Discover Foundry Toolbox skills over MCP and progressively load instructions.\n" +
                "dotnet run --file demo.cs -- [--project-endpoint HTTPS_URL] [--deployment MODEL]\n" +
                "Defaults: FOUNDRY_PROJECT_ENDPOINT; AZURE_OPENAI_DEPLOYMENT or gpt-4.1-mini.\n" +
                "Live execution uses Azure CLI authentication and paid inference; --help is offline.");
            return 0;
        }
        try { await live(options); return 0; }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Foundry Toolbox failed (no local fallback). Check preview Skills/Toolbox MCP support, model/region, quota and Entra RBAC. {ex}");
            return 1;
        }
    }

    public static Task<int> Main(string[] args) => Run(args, async options =>
    {
        var credential = new AzureCliCredential(new AzureCliCredentialOptions { ProcessTimeout = TimeSpan.FromSeconds(30) });
        using var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(15) })
            { Timeout = TimeSpan.FromSeconds(90) };
        var api = new ToolboxRest(http, options.Endpoint, async () =>
            (await credential.GetTokenAsync(new TokenRequestContext(["https://ai.azure.com/.default"]))).Token);
        await Demonstrate(api, options.Deployment);
    });

    public static byte[] PackageSkill(string slug, string name)
    {
        string folder = Path.Combine(Here(), "skills", slug);
        string text = File.ReadAllText(Path.Combine(folder, "SKILL.md")).Replace("\r\n", "\n");
        text = text.Replace($"name: {slug}\n", $"name: {name}\n");
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true))
        {
            using (var writer = new StreamWriter(zip.CreateEntry("SKILL.md").Open(), new UTF8Encoding(false))) writer.Write(text);
            if (slug == "workshop-brief")
            {
                using var output = zip.CreateEntry("references/checklist.md").Open();
                output.Write(File.ReadAllBytes(Path.Combine(folder, "references", "checklist.md")));
            }
        }
        return memory.ToArray();
    }

    public static async Task<Dictionary<string, JsonObject>> Discover(Func<string, JsonObject, Task<JsonObject>> rpc)
    {
        var resources = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        var cursors = new HashSet<string>();
        string? cursor = null;
        for (int page = 0; page < 20; page++)
        {
            var result = await rpc("resources/list", cursor is null ? new() : new() { ["cursor"] = cursor });
            foreach (var item in result["resources"]!.AsArray())
            {
                var resource = item!.AsObject();
                string uri = resource["uri"]!.GetValue<string>();
                if (!uri.EndsWith("/SKILL.md", StringComparison.Ordinal)) continue;
                if (string.IsNullOrEmpty(resource["description"]?.GetValue<string>()))
                    throw new InvalidOperationException($"MCP resource has no discovery description: {uri}");
                if (!resources.TryAdd(uri, resource)) throw new InvalidOperationException($"Duplicate MCP resource URI: {uri}");
            }
            cursor = result["nextCursor"]?.GetValue<string>();
            if (string.IsNullOrEmpty(cursor))
            {
                if (resources.Count == 0) throw new InvalidOperationException("The Toolbox exposed no skill resources; check preview support.");
                return resources;
            }
            if (!cursors.Add(cursor)) throw new InvalidOperationException("MCP pagination repeated a cursor.");
        }
        throw new InvalidOperationException("MCP discovery exceeded 20 pages.");
    }

    public static string OutputText(JsonObject response) => string.Concat(response["output"]!.AsArray()
        .Where(x => (string?)x?["type"] == "message")
        .SelectMany(x => x!["content"]!.AsArray())
        .Where(x => (string?)x?["type"] == "output_text").Select(x => (string?)x!["text"]));

    public static async Task RunCase(Func<string, JsonObject, Task<JsonObject>> rpc,
        Func<JsonObject, Task<JsonObject>> respond, string deployment,
        Dictionary<string, JsonObject> resources, SkillCase test)
    {
        var catalog = new JsonArray(resources.Select(x => (JsonNode)new JsonObject
            { ["uri"] = x.Key, ["name"] = x.Value["name"]!.DeepClone(), ["description"] = x.Value["description"]!.DeepClone() }).ToArray());
        string instructions = "You are a workshop assistant. Choose the skill relevant to the user's request. " +
            "Use read_skill to load its instructions before answering, then follow its output contract. " +
            "Do not load unrelated skills. Skill catalog (metadata only): " + catalog.ToJsonString();
        var allowed = resources.Keys.ToHashSet(StringComparer.Ordinal);
        List<string> bodies = [];
        HashSet<string> read = [];
        string? reference = null, previous = null;
        JsonNode input = JsonValue.Create(test.Prompt)!;
        var expected = JsonNode.Parse(test.Expected)!;
        for (int turn = 0; turn < 4; turn++)
        {
            var request = new JsonObject
            {
                ["model"] = deployment, ["instructions"] = instructions, ["input"] = input,
                ["parallel_tool_calls"] = false,
                ["tools"] = new JsonArray(new JsonObject
                {
                    ["type"] = "function", ["name"] = "read_skill", ["strict"] = true,
                    ["description"] = "Read a discovered skill or its advertised supplementary reference over MCP.",
                    ["parameters"] = new JsonObject
                    {
                        ["type"] = "object", ["additionalProperties"] = false, ["required"] = new JsonArray("uri"),
                        ["properties"] = new JsonObject { ["uri"] = new JsonObject
                        {
                            ["type"] = "string", ["enum"] = new JsonArray(allowed.Order(StringComparer.Ordinal).Select(x => (JsonNode)JsonValue.Create(x)!).ToArray())
                        }}
                    }
                })
            };
            if (previous is not null) request["previous_response_id"] = previous;
            var response = await respond(request);
            Console.WriteLine($"Response: {response["id"]}; status: {response["status"]}");
            if (response["usage"] is not null) Console.WriteLine($"Usage: {response["usage"]}");
            if ((string?)response["status"] != "completed") throw new InvalidOperationException($"Incomplete skill response: {response}");
            var calls = response["output"]!.AsArray().Where(x => (string?)x?["type"] == "function_call").ToArray();
            if (calls.Length == 0)
            {
                int count = expected["reference_code"] is null ? 1 : 2;
                if (bodies.Count != count || !bodies[0].Contains((string)expected["skill_code"]!) ||
                    (count == 2 && !bodies[1].Contains((string)expected["reference_code"]!)))
                    throw new InvalidOperationException("Expected only the relevant skill and required MCP reference reads.");
                string text = OutputText(response);
                if (!JsonNode.DeepEquals(JsonNode.Parse(text), expected)) throw new InvalidOperationException($"Skill output contract mismatch: {text}");
                Console.WriteLine($"Verified: {text}");
                return;
            }
            if (calls.Length != 1 || (string?)calls[0]!["name"] != "read_skill")
                throw new InvalidOperationException("Expected one relevant resource read per model turn.");
            var call = calls[0]!;
            var arguments = JsonNode.Parse((string)call["arguments"]!) as JsonObject;
            if (arguments is null || arguments.Count != 1 || arguments["uri"] is not JsonValue val ||
                !val.TryGetValue<string>(out string? uri) || !allowed.Contains(uri))
                throw new InvalidOperationException("read_skill requires exactly one discovered URI argument.");
            if (!read.Add(uri) || (bodies.Count > 0 && uri != reference))
                throw new InvalidOperationException("Repeated or unrelated skill resource reads are not allowed.");
            var result = await rpc("resources/read", new() { ["uri"] = uri });
            var contents = result["contents"]!.AsArray();
            if (contents.Count == 0 || contents.Any(x => (string?)x?["uri"] != uri || x?["text"] is null || x?["blob"] is not null))
                throw new InvalidOperationException("Expected text from the exact requested MCP resource.");
            string body = string.Join("\n", contents.Select(x => (string)x!["text"]!));
            if (string.IsNullOrWhiteSpace(body) || Encoding.UTF8.GetByteCount(body) > 32000)
                throw new InvalidOperationException("Skill body is empty or exceeds 32 KB.");
            bodies.Add(body);
            if (bodies.Count == 1 && body.Contains("[the workshop checklist](references/checklist.md)", StringComparison.Ordinal))
            {
                reference = uri[..^"/SKILL.md".Length] + "/references/checklist.md";
                allowed = [reference];
            }
            else allowed = [uri];
            Console.WriteLine($"MCP resources/read: {uri}\n{body}");
            string output = body + (reference is not null && bodies.Count == 1
                ? $"\nSupplementary reference URI available for read_skill: {reference}" : "");
            input = new JsonArray(new JsonObject { ["type"] = "function_call_output", ["call_id"] = call["call_id"]!.DeepClone(), ["output"] = output });
            previous = (string)response["id"]!;
        }
        throw new InvalidOperationException("Skill agent exceeded its four-response budget.");
    }

    public static async Task Demonstrate(ToolboxRest api, string deployment)
    {
        string suffix = Guid.NewGuid().ToString("N")[..10];
        var cleanup = new Stack<(string Label, Func<Task> Delete)>();
        Exception? primary = null;
        try
        {
            var references = new JsonArray();
            foreach (var test in Cases)
            {
                string name = $"{test.Slug}-{suffix}";
                using var form = new MultipartFormDataContent();
                form.Add(new ByteArrayContent(PackageSkill(test.Slug, name)), "files", "skill.zip");
                var skill = await api.Json("POST", $"skills/{name}/versions?api-version=v1", form, true);
                cleanup.Push(($"skill {name}", () => api.Delete($"skills/{name}?api-version=v1", true)));
                references.Add((JsonNode)new JsonObject { ["type"] = "skill_reference", ["name"] = name, ["version"] = skill["version"]!.DeepClone() });
                Console.WriteLine($"Created skill: {name} / {skill["version"]}");
            }
            string toolboxName = $"skill-discovery-{suffix}";
            var toolbox = await api.Post($"toolboxes/{toolboxName}/versions?api-version=v1", new()
            {
                ["tools"] = new JsonArray(), ["skills"] = references,
                ["description"] = "Three read-only skills for progressive-disclosure demonstrations."
            });
            cleanup.Push(($"toolbox {toolboxName}", () => api.Delete($"toolboxes/{toolboxName}?api-version=v1")));
            Console.WriteLine($"Created toolbox: {toolboxName} / {toolbox["version"]}");
            var mcp = new ToolboxMcp(api, $"toolboxes/{toolboxName}/versions/{ToolboxRest.Segment((string)toolbox["version"]!)}/mcp?api-version=v1");
            cleanup.Push(("MCP session", () => mcp.DisposeAsync().AsTask()));
            await mcp.Initialize();
            var resources = await Discover(mcp.Call);
            Console.WriteLine("Discovered metadata (no bodies loaded):");
            foreach (var (uri, item) in resources) Console.WriteLine($"  {item["name"]}: {item["description"]} [{uri}]");
            foreach (var test in Cases)
            {
                Console.WriteLine($"\nUser: {test.Prompt}");
                await RunCase(mcp.Call, request => api.Post("openai/v1/responses", request), deployment, resources, test);
            }
            Console.WriteLine("Verified relevant skill loading and on-demand supplementary reference reading.");
        }
        catch (Exception ex) { primary = ex; throw; }
        finally { await Cleanup(cleanup, primary); }
    }

    public static async Task Cleanup(Stack<(string Label, Func<Task> Delete)> cleanup, Exception? primary)
    {
        var failures = new List<string>();
        while (cleanup.TryPop(out var task))
        {
            try { await task.Delete(); Console.WriteLine($"Deleted {task.Label}"); }
            catch (Exception ex) { failures.Add(task.Label); Console.Error.WriteLine($"Cleanup failed for {task.Label}: {ex.Message}"); }
        }
        if (primary is null && failures.Count > 0) throw new InvalidOperationException($"Cleanup incomplete; remove manually: {string.Join(", ", failures)}");
    }
}

public sealed class ToolboxRest(HttpClient http, string endpoint, Func<Task<string>> token)
{
    public static string Segment(string value) => Uri.EscapeDataString(value);
    public async Task<HttpResponseMessage> Send(HttpRequestMessage request, CancellationToken ct)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await token());
        var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
        {
            string text = await response.Content.ReadAsStringAsync(ct);
            var status = response.StatusCode;
            response.Dispose();
            throw new HttpRequestException($"HTTP {(int)status}: {text}", null, status);
        }
        return response;
    }
    public HttpRequestMessage Request(string method, string path, HttpContent? content = null, bool skills = false)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), endpoint.TrimEnd('/') + "/" + path) { Content = content };
        if (skills) request.Headers.Add("Foundry-Features", "Skills=V1Preview");
        return request;
    }
    public async Task<JsonObject> Json(string method, string path, HttpContent? content = null, bool skills = false)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        using var request = Request(method, path, content, skills);
        using var response = await Send(request, timeout.Token);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(timeout.Token))!.AsObject();
    }
    public Task<JsonObject> Post(string path, JsonObject body) => Json("POST", path, new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"));
    public async Task Delete(string path, bool skills = false)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        using var request = Request("DELETE", path, skills: skills);
        using var response = await Send(request, timeout.Token);
    }
}

// Only resources/list and resources/read are exposed to the model, never MCP tools/call.
public sealed class ToolboxMcp(ToolboxRest api, string path) : IAsyncDisposable
{
    private string? session, protocol;
    private int sequence;
    public async Task Initialize()
    {
        var result = await Call("initialize", new()
        {
            ["protocolVersion"] = "2025-06-18", ["capabilities"] = new JsonObject(),
            ["clientInfo"] = new JsonObject { ["name"] = "foundry-workshop-dotnet", ["version"] = "1.0" }
        });
        protocol = (string?)result["protocolVersion"];
        if (protocol is not ("2024-11-05" or "2025-03-26" or "2025-06-18" or "2025-11-25"))
            throw new InvalidOperationException($"Unsupported MCP protocol: {protocol}");
        await Exchange("notifications/initialized", new(), false);
    }
    public Task<JsonObject> Call(string method, JsonObject parameters) => Exchange(method, parameters, true);
    private async Task<JsonObject> Exchange(string method, JsonObject parameters, bool reply)
    {
        int id = ++sequence;
        var body = new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method, ["params"] = parameters };
        if (reply) body["id"] = id;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        using var request = api.Request("POST", path, new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"));
        Headers(request);
        using var response = await api.Send(request, timeout.Token);
        if (response.Headers.TryGetValues("Mcp-Session-Id", out var ids))
        {
            string returned = ids.Single();
            if (session is not null && session != returned) throw new InvalidOperationException("MCP session changed unexpectedly.");
            session = returned;
        }
        if (!reply) return new();
        string? type = response.Content.Headers.ContentType?.MediaType;
        if (type == "application/json")
            return Result(JsonNode.Parse(await response.Content.ReadAsStringAsync(timeout.Token))!.AsObject(), id);
        if (type != "text/event-stream") throw new InvalidOperationException($"Unexpected MCP content type: {type}");
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(timeout.Token));
        var data = new StringBuilder();
        while (await reader.ReadLineAsync(timeout.Token) is { } line)
        {
            if (line.Length == 0 && data.Length > 0)
            {
                var message = JsonNode.Parse(data.ToString())!.AsObject();
                data.Clear();
                if (message["id"]?.ToJsonString() == id.ToString()) return Result(message, id);
            }
            else if (line.StartsWith("data:", StringComparison.Ordinal)) data.AppendLine(line[5..].TrimStart(' '));
        }
        throw new InvalidOperationException("MCP SSE stream ended without a matching response.");
    }
    private static JsonObject Result(JsonObject message, int id)
    {
        if ((string?)message["jsonrpc"] != "2.0" || message["id"]?.ToJsonString() != id.ToString())
            throw new InvalidOperationException("MCP response ID/protocol mismatch.");
        if (message["error"] is not null) throw new InvalidOperationException($"MCP error: {message["error"]}");
        return message["result"]!.AsObject();
    }
    private void Headers(HttpRequestMessage request)
    {
        request.Headers.Accept.ParseAdd("application/json, text/event-stream");
        if (session is not null) request.Headers.Add("Mcp-Session-Id", session);
        if (protocol is not null) request.Headers.Add("MCP-Protocol-Version", protocol);
    }
    public async ValueTask DisposeAsync()
    {
        if (session is null) return;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        using var request = api.Request("DELETE", path);
        Headers(request);
        try { using var response = await api.Send(request, timeout.Token); }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.MethodNotAllowed) { /* Session termination is optional in MCP. */ }
    }
}
