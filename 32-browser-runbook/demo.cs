#:property TargetFramework=net10.0
#:property PublishAot=false
#:package Azure.Identity@1.17.0

using Azure.Core;
using Azure.Identity;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

#if !OFFLINE_TESTS
return await Runbook.MainAsync(args);
#endif

public sealed class RunbookError(string message) : Exception(message);
public sealed record RunbookOptions(bool Help, bool Preflight, bool VerifyServices, bool Cleanup,
    string? Project, string? Deployment, string? Site, string Connection, string? RunId, string? Approval);

public static class Runbook
{
    public const string Audience = "https://ai.azure.com/.default";
    public const string Session = "Foundry Browser Lab";
    static string SourceDirectory([CallerFilePath] string file = "") => Path.GetDirectoryName(file)!;
    public static readonly string Root = SourceDirectory();
    public static string StateDirectory = Path.Combine(Root, ".azure");
    public static readonly Dictionary<string, string> Fields = new() { ["name"] = "Workshop Bot", ["email"] = "bot@example.invalid" };
    public static readonly Dictionary<string, string[]> Tools = new()
    {
        ["create_browser_session"] = [], ["close_browser_session"] = ["browserSessionId"],
        ["browser_navigate"] = ["browserSessionId", "url"], ["browser_snapshot"] = ["browserSessionId"],
        ["browser_find"] = ["browserSessionId", "text"], ["browser_click"] = ["browserSessionId", "target"],
        ["browser_fill_form"] = ["browserSessionId", "fields"]
    };
    public static readonly Dictionary<string, string[]> ModelParameters = new()
    {
        ["browser_navigate"] = ["url"], ["browser_snapshot"] = [],
        ["browser_find"] = ["text"], ["browser_click"] = ["target"], ["browser_fill_form"] = ["fields"]
    };
    public static JsonNode Json(object value) => JsonSerializer.SerializeToNode(value)!;
    public static string Id() => Guid.NewGuid().ToString("N");
    public static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    public static string Canonical(JsonNode? value) => Sort(value)?.ToJsonString(
        new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) ?? "null";
    static JsonNode? Sort(JsonNode? value) => value switch
    {
        JsonObject obj => new JsonObject(obj.OrderBy(k => k.Key, StringComparer.Ordinal)
            .Select(k => KeyValuePair.Create(k.Key, Sort(k.Value)))),
        JsonArray array => new JsonArray(array.Select(Sort).ToArray()),
        _ => value?.DeepClone()
    };
    public static string Digest(JsonNode action) => Hash(Canonical(action));
    public static bool SecureEqual(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
    public static void Require(bool condition, string message)
    {
        if (!condition) throw new RunbookError(message);
    }
    public static JsonNode ExpectedAction(string site, string run, string form) => Json(new
    {
        site, method = "POST", path = $"/api/runbook/{run}/submit", runId = run, formId = form,
        session = Session, name = Fields["name"], email = Fields["email"]
    });
    public static string Endpoint(string? value, string suffix)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != "https"
            || string.IsNullOrEmpty(uri.Host) || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment)
            || uri.Port != 443 || !uri.AbsolutePath.TrimEnd('/').EndsWith(suffix, StringComparison.Ordinal))
            throw new ArgumentException("Expected a plain HTTPS endpoint with the required path.");
        return value!.TrimEnd('/');
    }

    public static RunbookOptions Parse(string[] args, Func<string, string?>? env = null)
    {
        env ??= Environment.GetEnvironmentVariable;
        var values = new Dictionary<string, string>();
        var flags = new HashSet<string>();
        string[] names = ["--project-endpoint", "--deployment", "--site-endpoint", "--connection", "--run-id", "--approve-action"];
        for (int i = 0; i < args.Length; i++)
        {
            string key = args[i], value = "";
            int equals = key.IndexOf('=');
            if (equals >= 0) { value = key[(equals + 1)..]; key = key[..equals]; }
            if (key is "--help" or "-h" or "--preflight" or "--verify-services" or "--cleanup")
            {
                if (equals >= 0) throw new ArgumentException("Flags do not take values.");
                flags.Add(key);
            }
            else if (names.Contains(key))
            {
                if (equals < 0 && (++i >= args.Length || args[i].StartsWith("--")))
                    throw new ArgumentException("Missing option value.");
                values[key] = equals >= 0 ? value : args[i];
            }
            else throw new ArgumentException("Unknown argument.");
        }
        string? Get(string key, string name) => values.TryGetValue(key, out string? value) ? value : env(name);
        bool help = flags.Contains("--help") || flags.Contains("-h"), preflight = flags.Contains("--preflight"),
            verify = flags.Contains("--verify-services"), cleanup = flags.Contains("--cleanup");
        string? project = Get("--project-endpoint", "FOUNDRY_PROJECT_ENDPOINT"),
            deployment = Get("--deployment", "AZURE_OPENAI_DEPLOYMENT"),
            site = Get("--site-endpoint", "WORKSHOP_TOOL_ENDPOINT"),
            connection = Get("--connection", "BROWSER_AUTOMATION_PROJECT_CONNECTION_ID") ?? env("BROWSER_AUTOMATION_CONNECTION_NAME"),
            run = values.GetValueOrDefault("--run-id"), approval = values.GetValueOrDefault("--approve-action");
        if (help) return new(true, preflight, verify, cleanup, project, deployment, site, connection ?? "", run, approval);
        if (preflight && verify || cleanup && approval is not null)
            throw new ArgumentException("Mutually exclusive options.");
        if (!preflight && new[] { project, deployment, site }.Any(string.IsNullOrEmpty))
        {
            string path = Path.Combine(StateDirectory, "deployment.json");
            if (File.Exists(path))
            {
                try
                {
                    var outputs = JsonNode.Parse(File.ReadAllText(path))!["outputs"]!.AsObject();
                    string? Output(string key) => outputs[key]?["value"]?.GetValue<string>();
                    if (string.IsNullOrEmpty(project)) project = Output("projectEndpoint");
                    if (string.IsNullOrEmpty(site)) site = Output("toolEndpoint");
                    if (string.IsNullOrEmpty(deployment)) deployment = Output("deployment");
                }
                catch { throw new ArgumentException("Cannot read deployment outputs."); }
            }
        }
        if (connection is null || !(Regex.IsMatch(connection, @"\A[A-Za-z0-9][A-Za-z0-9_-]{0,63}\z") ||
            Regex.IsMatch(connection, @"\A/subscriptions/[^/]+/resourceGroups/[^/]+/providers/Microsoft\.CognitiveServices/accounts/[^/]+/projects/[^/]+/connections/[^/]+\z")))
            throw new ArgumentException("Set BROWSER_AUTOMATION_CONNECTION_NAME or BROWSER_AUTOMATION_PROJECT_CONNECTION_ID or --connection.");
        if (preflight)
        {
            if (run is not null || approval is not null || cleanup) throw new ArgumentException("--preflight cannot operate on a run.");
            return new(false, true, false, false, project, deployment, site, connection, null, null);
        }
        project = Endpoint(project, "");
        if (!Regex.IsMatch(new Uri(project).AbsolutePath, @"\A/api/projects/[^/]+\z"))
            throw new ArgumentException("Project path must be /api/projects/{project-name}.");
        site = Endpoint(site, "/api/runbook");
        if (string.IsNullOrWhiteSpace(deployment)) throw new ArgumentException("Set deployment from the deployment output.");
        if ((run is not null) != (approval is not null || cleanup) || verify && run is not null
            || run is not null && !Regex.IsMatch(run, @"\A[a-f0-9]{32}\z")
            || approval is not null && !Regex.IsMatch(approval, @"\A[a-f0-9]{64}\z"))
            throw new ArgumentException("Use --run-id (32 hex) with exactly one of --approve-action (64 hex SHA-256) or --cleanup.");
        return new(false, false, verify, cleanup, project, deployment, site, connection, run, approval);
    }

    public static async Task<int> MainAsync(string[] args, Func<RunbookOptions, Task>? execute = null)
    {
        RunbookOptions options;
        try { options = Parse(args); }
        catch (ArgumentException e) { Console.Error.WriteLine(e.Message); return 2; }
        if (options.Help)
        {
            Console.WriteLine("""
                Native Foundry Browser Automation runbook (synthetic controlled fixture only).
                dotnet run --file demo.cs --framework net10.0 -- [--preflight | --verify-services]
                  [--project-endpoint HTTPS] [--site-endpoint HTTPS/api/runbook] [--deployment NAME]
                  [--connection NAME_OR_RESOURCE_ID] [--run-id HEX32 (--approve-action SHA256 | --cleanup)]
                Defaults: FOUNDRY_PROJECT_ENDPOINT, WORKSHOP_TOOL_ENDPOINT, AZURE_OPENAI_DEPLOYMENT,
                BROWSER_AUTOMATION_PROJECT_CONNECTION_ID or BROWSER_AUTOMATION_CONNECTION_NAME.
                Missing endpoint/deployment values fall back to .azure/deployment.json.
                --preflight checks connection configuration only, no clients/authentication/network.
                Default run drafts only; approval requires the exact printed digest in a later invocation.
                """);
            return 0;
        }
        if (options.Preflight)
        {
            Console.WriteLine("Configuration preflight passed; no Azure requests. Manually connect Browser Automation using project managed identity and enable remote MCP preview, then --verify-services.");
            return 0;
        }
        try
        {
            if (execute is not null) await execute(options);
            else
            {
                var credential = new AzureCliCredential();
                using var http = new HttpClient(new SocketsHttpHandler
                {
                    AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(15)
                }) { Timeout = TimeSpan.FromSeconds(180) };
                var api = new RunbookApi(http, options.Project!,
                    async () => (await credential.GetTokenAsync(new TokenRequestContext([Audience]))).Token);
                await Execute(options, api, http);
            }
            return 0;
        }
        catch (Exception e)
        {
            if (e is RunbookError) Console.Error.WriteLine(e.Message);
            Console.Error.WriteLine($"Run failed ({e.GetType().Name}); no success claimed. Inspect service state; do not retry submission.");
            return 1;
        }
    }

    public static void AuthorizeDraft(string name, JsonObject arguments, string site, string run)
    {
        Require(ModelParameters.TryGetValue(name, out var allowed) &&
            arguments.Select(a => a.Key).ToHashSet().SetEquals(allowed), "Unauthorized model tool/parameters.");
        if (name == "browser_navigate")
            Require(new[] { $"{site}/{run}/site", $"{site}/{run}/form" }.Contains(arguments["url"]!.GetValue<string>()),
                "Navigation outside this run is forbidden.");
        if (name == "browser_click")
            Require(new[] { "#session", "#save-draft" }.Contains(arguments["target"]!.GetValue<string>()),
                "Submission/arbitrary clicks disabled during drafting.");
        if (name == "browser_find") Require(arguments["text"]!.GetValue<string>() == Session, "Only requested session may be searched.");
        if (name == "browser_fill_form")
        {
            var fields = arguments["fields"] as JsonArray;
            Require(fields?.Count == 2 && Fields.All(f => fields.Any(v =>
                JsonNode.DeepEquals(v, Json(new { target = "#" + f.Key, value = f.Value })))), "Only exact synthetic form values permitted.");
        }
    }
    public static JsonArray ModelTools() => new(ModelParameters.Select(pair =>
    {
        var properties = new JsonObject();
        foreach (string key in pair.Value)
            properties[key] = key == "fields" ? Json(new
            {
                type = "array", items = new
                {
                    type = "object", properties = new { target = new { type = "string" }, value = new { type = "string" } },
                    required = new[] { "target", "value" }, additionalProperties = false
                }
            }) : Json(new { type = "string" });
        return Json(new
        {
            type = "function", name = pair.Key, description = "Managed remote " + pair.Key,
            parameters = new { type = "object", properties, required = pair.Value, additionalProperties = false }, strict = true
        });
    }).ToArray());

    public static async Task Draft(RunbookApi api, string deployment, ManagedBrowser browser, string site, string run)
    {
        var history = new JsonArray(Json(new
        {
            role = "user", content = $"Draft only. Start at {site}/{run}/site. Locate {Session}. " +
                $"Fill Name={Fields["name"]}, Email={Fields["email"]}. " +
                "Use selectors #session, #name, #email and #save-draft after observing them. Save draft, inspect fresh snapshot; stop before submitting."
        }));
        string instructions = await File.ReadAllTextAsync(Path.Combine(Root, "SKILL.md"));
        for (int i = 0; i < 16; i++)
        {
            var response = await api.Send("POST", "/openai/v1/responses", new
            {
                model = deployment, instructions, input = history, tools = ModelTools(),
                parallel_tool_calls = false, store = false, max_output_tokens = 1800
            });
            Require(response["status"]!.GetValue<string>() == "completed", "Draft response incomplete.");
            var output = response["output"]!.AsArray();
            var calls = output.Where(o => o!["type"]!.GetValue<string>() == "function_call").ToList();
            foreach (var item in output) history.Add(item!.DeepClone());
            if (calls.Count == 0)
            {
                Require(new[] { "browser_navigate", "browser_fill_form", "browser_click" }.All(browser.Calls.Contains),
                    "No managed navigation/fill/save evidence; model text is not proof.");
                return;
            }
            Require(calls.Count == 1, "Sequential browser calls required.");
            var call = calls[0]!;
            string name = call["name"]!.GetValue<string>();
            var arguments = JsonNode.Parse(call["arguments"]!.GetValue<string>())!.AsObject();
            AuthorizeDraft(name, arguments, site, run);
            var result = await browser.Call(name, arguments);
            history.Add(Json(new { type = "function_call_output", call_id = call["call_id"]!.GetValue<string>(), output = Canonical(result) }));
        }
        throw new RunbookError("Draft exceeded bounded tool-call budget.");
    }

    public static void VerifyDraft(JsonNode state, JsonNode action, JsonNode? snapshot)
    {
        string text = Canonical(snapshot);
        Require(JsonNode.DeepEquals(state["action"], action) &&
            JsonNode.DeepEquals(state["draft"], Json(new { name = Fields["name"], email = Fields["email"], formId = action["formId"]!.GetValue<string>() })) &&
            state["record"] is null && state["permit"] is null &&
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() < (state["expires"]?.GetValue<long>() ?? 0) &&
            new[] { "SYNTHETIC ONLY", Session, action["formId"]!.GetValue<string>(), Fields["name"], Fields["email"] }.All(text.Contains),
            "Actual page/form and server draft do not match exact action.");
    }
    public static async Task Prepare(RunbookApi api, string deployment, ManagedBrowser browser, Fixture fixture, JsonNode action)
    {
        await Draft(api, deployment, browser, fixture.Site, fixture.RunId!);
        var snapshot = await browser.Call("browser_snapshot", new());
        var state = await fixture.Request("state");
        VerifyDraft(state, action, snapshot);
        bool rejected = false;
        try { AuthorizeDraft("browser_click", new JsonObject { ["target"] = "#submit" }, fixture.Site, fixture.RunId!); }
        catch (RunbookError) { rejected = true; }
        Require(rejected, "Host approval gate unexpectedly allowed Submit.");
        var page = await browser.Call("browser_snapshot", new());
        var after = await fixture.Request("state");
        VerifyDraft(after, action, page);
        Require((after["rejected"]?.GetValue<int>() ?? 0) == (state["rejected"]?.GetValue<int>() ?? 0),
            "Unexpected server submission attempt during drafting.");
        Console.WriteLine("Verified: actual filled draft; unapproved Submit rejected BEFORE remote execution; no registration record.");
    }
    public static async Task Submit(ManagedBrowser browser, Fixture fixture, JsonNode action, string approval)
    {
        if (!SecureEqual(approval, Digest(action))) throw new ArgumentException("Approval mismatch; no permit granted.");
        await browser.Call("browser_navigate", new JsonObject { ["url"] = $"{fixture.Site}/{fixture.RunId}/form" });
        var snapshot = await browser.Call("browser_snapshot", new());
        VerifyDraft(await fixture.Request("state"), action, snapshot);
        await fixture.Request("approve", "POST", new { digest = approval });
        // Never retry this mutation, even when the response is lost.
        await browser.Call("browser_click", new JsonObject { ["target"] = "#submit" });
        var receipt = await browser.Call("browser_snapshot", new());
        var state = await fixture.Request("state");
        var record = state["record"];
        string? id = record?["id"]?.GetValue<string>();
        Require(record is not null && !string.IsNullOrEmpty(id) && JsonNode.DeepEquals(record["action"], action)
            && state["permit"] is null && Canonical(receipt).Contains(id!) && Canonical(receipt).Contains("Registration recorded"),
            "Submission not proven by actual receipt AND stored record.");
        Console.WriteLine($"Verified synthetic registration record: {id} (single-use permit consumed).");
    }

    public static string PendingPath(string run) => Path.Combine(StateDirectory, $"pending-{run}.json");
    public static void SavePending(JsonNode value)
    {
        Directory.CreateDirectory(StateDirectory);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(StateDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using var stream = new FileStream(PendingPath(value["action"]!["runId"]!.GetValue<string>()), options);
        using var writer = new StreamWriter(stream);
        writer.Write(value.ToJsonString());
    }
    public static JsonNode ReadPending(RunbookOptions options)
    {
        var pending = JsonNode.Parse(File.ReadAllText(PendingPath(options.RunId!)))!;
        var action = pending["action"]!;
        Require(JsonNode.DeepEquals(action, ExpectedAction(options.Site!, options.RunId!, action["formId"]!.GetValue<string>())),
            "Saved exact action differs from configured site/run.");
        Require(pending["cleanupOnly"]?.GetValue<bool>() != true || options.Cleanup, "Prior attempt consumed run; only --cleanup permitted.");
        Require(options.Approval is null || SecureEqual(options.Approval, Digest(action)), "Exact-action approval mismatch.");
        Require(pending["projectEndpoint"]!.GetValue<string>() == options.Project &&
            pending["connection"]!.GetValue<string>() == options.Connection, "Saved run belongs to another project/connection.");
        return pending;
    }
    public static async Task Execute(RunbookOptions options, RunbookApi api, HttpClient http)
    {
        string site = options.Site!;
        if (options.RunId is not null)
        {
            var pending = ReadPending(options);
            var action = pending["action"]!;
            var fixture = new Fixture(http, site, options.RunId, pending["control"]!.GetValue<string>());
            string path = PendingPath(options.RunId);
            string claimed = Path.Combine(StateDirectory, $"claimed-{options.RunId}-{Id()}.json");
            File.Move(path, claimed); // Atomic single-use claim; concurrent/replayed approvals cannot execute.
            try
            {
                if (!options.Cleanup)
                {
                    await using var browser = await ManagedBrowser.Connect(api, options.Connection, false);
                    await Submit(browser, fixture, action, options.Approval!);
                }
            }
            finally
            {
                try { await fixture.Request("delete", "DELETE"); }
                catch
                {
                    pending["cleanupOnly"] = true;
                    await File.WriteAllTextAsync(claimed, pending.ToJsonString());
                    File.Move(claimed, path);
                    Console.WriteLine($"Cleanup failed; capability retained. Run: dotnet run --file demo.cs --framework net10.0 -- --run-id {options.RunId} --cleanup");
                    throw;
                }
                File.Delete(claimed);
            }
            Console.WriteLine("Run state deleted.");
            return;
        }
        var health = await new Fixture(http, site).Request("health");
        Require(JsonNode.DeepEquals(health, Json(new { fixture = "browser-runbook-v1", syntheticOnly = true, site })),
            "Controlled fixture identity/site preflight failed.");
        string connectionName = options.Connection.Split('/').Last();
        var connection = await api.Send("GET", "/connections/" + Uri.EscapeDataString(connectionName));
        string connectionId = connection["id"]!.GetValue<string>();
        Require(!options.Connection.StartsWith('/') || connectionId.Equals(options.Connection, StringComparison.OrdinalIgnoreCase),
            "Connection does not belong to configured project.");
        await using var managed = await ManagedBrowser.Connect(api, connectionId, options.VerifyServices);
        if (options.VerifyServices)
        {
            Console.WriteLine("Service verification passed: fixture, connection, native Toolbox tools/parameter schemas; no browser/model call.");
            return;
        }
        string run = Id(), form = Id(), control = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var remote = new Fixture(http, site, run, control);
        var expected = ExpectedAction(site, run, form);
        bool retain = false;
        JsonNode Pending(bool cleanupOnly = false) => Json(new
        {
            action = expected, control, projectEndpoint = options.Project, connection = options.Connection, cleanupOnly
        });
        try
        {
            var created = await remote.Request("create", "PUT", new { formId = form, controlHash = Hash(control) });
            Require(JsonNode.DeepEquals(created["action"], expected), "Server exact action differs.");
            await Prepare(api, options.Deployment!, managed, remote, expected);
            var pending = Pending();
            pending["expires"] = created["expires"]!.DeepClone();
            SavePending(pending);
            retain = true;
            Console.WriteLine("Review this exact action:\n" + expected.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine($"No approval granted. Pending expires in 30 minutes.\nApprove once: dotnet run --file demo.cs --framework net10.0 -- --run-id {run} --approve-action {Digest(expected)}\nOr delete: dotnet run --file demo.cs --framework net10.0 -- --run-id {run} --cleanup");
        }
        finally
        {
            if (!retain)
            {
                try { await remote.Request("delete", "DELETE"); }
                catch
                {
                    SavePending(Pending(true));
                    Console.WriteLine($"Cleanup failed. Run: dotnet run --file demo.cs --framework net10.0 -- --run-id {run} --cleanup");
                    throw;
                }
            }
        }
    }
}

public sealed class Fixture(HttpClient http, string site, string? runId = null, string? control = null)
{
    public string Site => site;
    public string? RunId => runId;
    public async Task<JsonNode> Request(string operation, string method = "GET", object? body = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), site + (runId is null ? "" : "/" + runId) + "/" + operation);
        if (control is not null) request.Headers.Add("x-run-control", control);
        if (body is not null) request.Content = new StringContent(Runbook.Json(body).ToJsonString(), Encoding.UTF8, "application/json");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var response = await http.SendAsync(request, deadline.Token);
        if (operation == "delete" && response.StatusCode == HttpStatusCode.NotFound) return new JsonObject();
        response.EnsureSuccessStatusCode();
        string text = await response.Content.ReadAsStringAsync(deadline.Token);
        return string.IsNullOrWhiteSpace(text) ? new JsonObject() : JsonNode.Parse(text)!;
    }
}

public sealed class RunbookApi(HttpClient http, string endpoint, Func<Task<string>> token)
{
    public string Endpoint => endpoint;
    public HttpClient Http => http;
    public Func<Task<string>> Token => token;
    public async Task<JsonNode> Send(string method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method),
            endpoint + path + (path.StartsWith("/openai/") ? "" : "?api-version=v1"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await token());
        if (body is not null) request.Content = new StringContent(Runbook.Json(body).ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await http.SendAsync(request);
        if (!response.IsSuccessStatusCode) throw new HttpRequestException("Native service HTTP failure.", null, response.StatusCode);
        string text = await response.Content.ReadAsStringAsync();
        return string.IsNullOrWhiteSpace(text) ? new JsonObject() : JsonNode.Parse(text)!;
    }
}

public sealed class ManagedBrowser : IAsyncDisposable
{
    readonly RunbookApi api;
    readonly string toolbox;
    string? version, sessionHeader, browserId;
    string protocol = "2025-03-26";
    int requestId;
    readonly Dictionary<string, string> names = [];
    public readonly List<string> Calls = [];
    ManagedBrowser(RunbookApi api, string toolbox) => (this.api, this.toolbox) = (api, toolbox);
    string McpUrl => $"{api.Endpoint}/toolboxes/{toolbox}/versions/{Uri.EscapeDataString(version!)}/mcp?api-version=v1";
    public static async Task<ManagedBrowser> Connect(RunbookApi api, string connection, bool preflight)
    {
        if (!connection.StartsWith('/'))
            connection = (await api.Send("GET", "/connections/" + Uri.EscapeDataString(connection)))["id"]!.GetValue<string>();
        var browser = new ManagedBrowser(api, "browser-runbook-" + Runbook.Id());
        Console.WriteLine($"Temporary native toolbox: {browser.toolbox}");
        try
        {
            var created = await api.Send("POST", $"/toolboxes/{browser.toolbox}/versions", new
            {
                description = "Native managed Browser Automation; synthetic workshop only.",
                tools = new[] { new { type = "browser_automation",
                    browser_automation = new { connection = new { project_connection_id = connection } } } }
            });
            browser.version = created["version"]!.GetValue<string>();
            var initialized = await browser.Rpc("initialize", Runbook.Json(new
            {
                protocolVersion = browser.protocol, capabilities = new { },
                clientInfo = new { name = "native-browser-runbook", version = "1.0" }
            }));
            string negotiated = initialized["protocolVersion"]!.GetValue<string>();
            Runbook.Require(negotiated is "2025-03-26" or "2025-06-18" or "2024-11-05", "Unsupported MCP protocol.");
            browser.protocol = negotiated;
            await browser.Rpc("notifications/initialized", new JsonObject(), true);
            var tools = new JsonArray();
            string? cursor = null;
            var cursors = new HashSet<string>();
            do
            {
                var page = await browser.Rpc("tools/list", cursor is null ? new JsonObject() : new JsonObject { ["cursor"] = cursor });
                foreach (var item in page["tools"]!.AsArray()) tools.Add(item!.DeepClone());
                cursor = page["nextCursor"]?.GetValue<string>();
                Runbook.Require(string.IsNullOrEmpty(cursor) || cursors.Add(cursor) && cursors.Count < 20, "Invalid Toolbox pagination.");
            } while (!string.IsNullOrEmpty(cursor));
            browser.Configure(tools);
            if (!preflight)
            {
                browser.browserId = SessionId(await browser.Call("create_browser_session", new()));
                Runbook.Require(!string.IsNullOrEmpty(browser.browserId), "No browserSessionId from native create.");
            }
            return browser;
        }
        catch { await browser.DisposeAsync(); throw; }
    }
    public void Configure(JsonArray tools)
    {
        foreach (var (shortName, parameters) in Runbook.Tools)
        {
            var candidates = tools.Where(t => t!["name"]!.GetValue<string>().Split('.').Last() == shortName).ToList();
            Runbook.Require(candidates.Count == 1, $"Toolbox must expose exactly one {shortName}; preview unavailable.");
            var tool = candidates[0]!;
            var schema = tool["inputSchema"]!;
            Runbook.Require(parameters.All(p => schema["properties"]!.AsObject().ContainsKey(p)), $"Unsupported parameters for {shortName}.");
            Runbook.Require(schema["required"] is null || schema["required"]!.AsArray().All(p => parameters.Contains(p!.GetValue<string>())),
                $"New required parameters for {shortName}.");
            names[shortName] = tool["name"]!.GetValue<string>();
        }
    }
    public static JsonNode? ResultValue(JsonNode result)
    {
        Runbook.Require(result["isError"]?.GetValue<bool>() != true, "Managed tool MCP error.");
        var texts = result["content"]?.AsArray().Where(b => b!["type"]?.GetValue<string>() == "text")
            .Select(b => b!["text"]!.GetValue<string>()).ToList() ?? [];
        Runbook.Require(!texts.Any(t => t.Contains("ServerError")), "Managed browser ServerError.");
        JsonNode? value = result["structuredContent"]?.DeepClone();
        if (value is null)
        {
            if (texts.Count == 1)
            {
                try { value = JsonNode.Parse(texts[0]); } catch (JsonException) { }
            }
            value ??= JsonValue.Create(string.Join("\n", texts));
        }
        if (value is JsonObject obj)
            Runbook.Require(obj["error"] is null && obj["isError"]?.GetValue<bool>() != true &&
                obj["status"]?.GetValue<string>() is not ("error" or "failed"), "Managed browser structured execution error.");
        return value;
    }
    public static string? SessionId(JsonNode? value)
    {
        if (value is JsonValue scalar && scalar.TryGetValue<string>(out string? text))
        {
            try { return SessionId(JsonNode.Parse(text)); } catch (JsonException) { return null; }
        }
        if (value is JsonObject obj)
        {
            if (obj["browserSessionId"] is JsonValue id && id.TryGetValue<string>(out string? found) && !string.IsNullOrEmpty(found)) return found;
            return obj.Select(p => SessionId(p.Value)).FirstOrDefault(s => s is not null);
        }
        return value is JsonArray array ? array.Select(SessionId).FirstOrDefault(s => s is not null) : null;
    }
    public async Task<JsonNode?> Call(string name, JsonObject arguments)
    {
        Runbook.Require(names.ContainsKey(name), "Tool is not host-allowlisted.");
        var supplied = arguments.DeepClone().AsObject();
        if (name != "create_browser_session")
        {
            Runbook.Require(browserId is not null, "No native browser session.");
            supplied["browserSessionId"] = browserId;
        }
        var value = ResultValue(await Rpc("tools/call", new JsonObject { ["name"] = names[name], ["arguments"] = supplied }));
        Calls.Add(name);
        Console.WriteLine($"Managed tool completed: {name}");
        return value;
    }
    async Task<JsonNode> Rpc(string method, JsonNode parameters, bool notification = false)
    {
        int id = ++requestId;
        var body = new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method, ["params"] = parameters.DeepClone() };
        if (!notification) body["id"] = id;
        using var request = new HttpRequestMessage(HttpMethod.Post, McpUrl);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await api.Token());
        request.Headers.Accept.ParseAdd("application/json, text/event-stream");
        request.Headers.Add("MCP-Protocol-Version", protocol);
        if (sessionHeader is not null) request.Headers.Add("Mcp-Session-Id", sessionHeader);
        request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var headerDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        using var response = await api.Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, headerDeadline.Token);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(300));
        if (!response.IsSuccessStatusCode) throw new HttpRequestException("Native MCP HTTP failure.", null, response.StatusCode);
        if (response.Headers.TryGetValues("Mcp-Session-Id", out var sessions)) sessionHeader = sessions.Single();
        if (notification) return new JsonObject();
        if (response.Content.Headers.ContentType?.MediaType == "text/event-stream")
        {
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(deadline.Token));
            var data = new List<string>();
            while (await reader.ReadLineAsync(deadline.Token) is { } line)
            {
                if (line.Length == 0 && data.Count > 0)
                {
                    var message = JsonNode.Parse(string.Join("\n", data))!;
                    data.Clear();
                    if (message["id"]?.ToJsonString() == id.ToString()) return RpcResult(message);
                }
                else if (line.StartsWith("data:")) data.Add(line[5..].TrimStart(' '));
            }
            throw new RunbookError("MCP stream ended without matching response; no retry.");
        }
        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync(deadline.Token))!;
        Runbook.Require(json["id"]?.ToJsonString() == id.ToString(), "MCP response ID mismatch.");
        return RpcResult(json);
    }
    static JsonNode RpcResult(JsonNode value)
    {
        Runbook.Require(value["error"] is null && value["result"] is not null, "MCP JSON-RPC error.");
        return value["result"]!.DeepClone();
    }
    public async ValueTask DisposeAsync()
    {
        var failures = new List<string>();
        if (browserId is not null)
        {
            try { await Call("close_browser_session", new()); }
            catch { failures.Add("browser session"); }
            finally { browserId = null; }
        }
        if (sessionHeader is not null)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Delete, McpUrl);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await api.Token());
                request.Headers.Add("Mcp-Session-Id", sessionHeader);
                request.Headers.Add("MCP-Protocol-Version", protocol);
                using var response = await api.Http.SendAsync(request);
                if (response.StatusCode is not (HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed)) response.EnsureSuccessStatusCode();
            }
            catch { failures.Add("MCP session"); }
            finally { sessionHeader = null; }
        }
        try
        {
            await api.Send("DELETE", $"/toolboxes/{toolbox}" + (version is null ? "" : "/versions/" + Uri.EscapeDataString(version)));
        }
        catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound) { }
        catch { failures.Add($"toolbox {toolbox}"); }
        if (failures.Count > 0) throw new RunbookError("Cleanup failed; inspect " + string.Join(", ", failures) + ".");
    }
}
