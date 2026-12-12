#!/usr/bin/env dotnet
#:property TargetFramework=net10.0
#:package Azure.Identity@1.17.1

using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Azure.Core;
using Azure.Identity;

public static class AnalystDemo
{
    public static string Here([CallerFilePath] string file = "") => Path.GetDirectoryName(file)!;
    public record Options(string Endpoint, string Deployment, bool SaveArtifacts);
    public const string Csv = "workshop,session,attendees,cost_cents\nFoundry,F1,12,18000\nAgents,A1,9,18000\nFoundry,F2,8,12000\nAgents,A2,11,22000\nFoundry,F3,10,15000\nAgents,A3,5,10000\n";
    // Independent validation oracle: never sent to the model or used to produce artifacts.
    public const string Expected = """{"skill_code":"CSV-ANALYST-V1","row_count":6,"total_attendees":55,"total_cost_cents":95000,"by_workshop":[{"workshop":"Agents","attendees":25,"cost_cents":50000},{"workshop":"Foundry","attendees":30,"cost_cents":45000}]}""";
    public static readonly string[] ArtifactNames = ["report.json", "attendance-cost.png"];

    public static Options? Parse(string[] args, Func<string, string?> env)
    {
        string? endpoint = env("FOUNDRY_PROJECT_ENDPOINT");
        string deployment = env("AZURE_OPENAI_DEPLOYMENT") ?? "gpt-4.1-mini";
        bool save = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] is "--help" or "-h") return null;
            if (args[i] == "--save-artifacts") { save = true; continue; }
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
            throw new ArgumentException("Set FOUNDRY_PROJECT_ENDPOINT to the Bicep project's HTTPS projectEndpoint URL.");
        if (string.IsNullOrWhiteSpace(deployment)) throw new ArgumentException("--deployment must not be empty.");
        return new(endpoint!.TrimEnd('/'), deployment, save);
    }

    public static async Task<int> Run(string[] args, Func<Options, Task> live, Func<string, string?>? env = null)
    {
        Options? options;
        try { options = Parse(args, env ?? Environment.GetEnvironmentVariable); }
        catch (ArgumentException ex) { Console.Error.WriteLine(ex.Message); return 2; }
        if (options is null)
        {
            Console.WriteLine("Run a pinned instructional skill with Foundry's native Code Interpreter.\n" +
                "dotnet run --file demo.cs -- [--project-endpoint HTTPS_URL] [--deployment MODEL] [--save-artifacts]\n" +
                "Defaults: FOUNDRY_PROJECT_ENDPOINT; AZURE_OPENAI_DEPLOYMENT or gpt-4.1-mini.\n" +
                "Verified downloads stay in memory unless --save-artifacts writes this lab's .azure/artifacts.\n" +
                "Live execution uses Azure CLI authentication, paid inference and a billable cloud sandbox. Help is offline.");
            return 0;
        }
        try { await live(options); return 0; }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Foundry CSV analyst failed; no local-computation fallback. Check preview Skills, native Code Interpreter/containers support, model/region, quota and Entra RBAC. Service/validation error: {ex}");
            return 1;
        }
    }

    public static Task<int> Main(string[] args) => Run(args, async options =>
    {
        var credential = new AzureCliCredential(new AzureCliCredentialOptions { ProcessTimeout = TimeSpan.FromSeconds(30) });
        using var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(15) })
            { Timeout = TimeSpan.FromSeconds(180) };
        var api = new AnalystRest(http, options.Endpoint, async () =>
            (await credential.GetTokenAsync(new TokenRequestContext(["https://ai.azure.com/.default"]))).Token);
        await Demonstrate(api, options.Deployment, options.SaveArtifacts);
    });

    public static (byte[] Package, byte[] Content) SkillPackage(string name)
    {
        string text = File.ReadAllText(Path.Combine(Here(), "skills", "csv-analyst", "SKILL.md"))
            .Replace("\r\n", "\n").Replace("name: csv-analyst\n", $"name: {name}\n");
        byte[] content = Encoding.UTF8.GetBytes(text);
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true))
        {
            using var output = zip.CreateEntry("SKILL.md").Open();
            output.Write(content);
        }
        return (memory.ToArray(), content);
    }

    public static string DownloadedInstructions(byte[] package, byte[] expected)
    {
        using var memory = new MemoryStream(package);
        using var zip = new ZipArchive(memory, ZipArchiveMode.Read);
        var files = zip.Entries.Where(x => !x.FullName.EndsWith('/')).ToArray();
        if (files.Length != 1 || files[0].FullName.Split('/')[^1] != "SKILL.md")
            throw new InvalidOperationException("Downloaded skill must contain exactly one SKILL.md.");
        if (files[0].Length != expected.Length) throw new InvalidOperationException("Downloaded skill content differs from pinned upload.");
        using var input = files[0].Open();
        byte[] content = new byte[expected.Length];
        input.ReadExactly(content);
        if (input.ReadByte() != -1 || !content.AsSpan().SequenceEqual(expected))
            throw new InvalidOperationException("Downloaded skill content differs from pinned upload.");
        return new UTF8Encoding(false, true).GetString(content);
    }

    public static Dictionary<string, string> ExecutionCitations(JsonObject response, string container)
    {
        Console.WriteLine($"Response {response["id"]}: {response["status"]}");
        var calls = response["output"]!.AsArray().Where(x => (string?)x?["type"] == "code_interpreter_call").ToArray();
        bool marker = false;
        foreach (var call in calls)
        {
            Console.WriteLine($"Execution {call!["id"]}: {call["status"]}; container={call["container_id"]}\nExecuted code:\n{call["code"]}");
            foreach (var output in call["outputs"] as JsonArray ?? [])
                if ((string?)output?["type"] == "logs")
                {
                    string logs = (string)output!["logs"]!;
                    Console.WriteLine($"Sandbox logs:\n{logs}");
                    marker |= logs.Contains("CSV_ANALYSIS_EXECUTED", StringComparison.Ordinal);
                }
        }
        if ((string?)response["status"] != "completed") throw new InvalidOperationException($"Response did not complete: {response}");
        if (calls.Length == 0 || calls.Any(x => (string?)x!["status"] != "completed" ||
            (string?)x["container_id"] != container || string.IsNullOrEmpty((string?)x["code"])))
            throw new InvalidOperationException("Missing successful native Code Interpreter execution in our container.");
        if (!marker) throw new InvalidOperationException("Missing sandbox execution log marker.");
        var citations = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in response["output"]!.AsArray().Where(x => (string?)x?["type"] == "message"))
            foreach (var content in item!["content"]!.AsArray().Where(x => (string?)x?["type"] == "output_text"))
            {
                Console.WriteLine((string?)content!["text"]);
                foreach (var citation in content["annotations"] as JsonArray ?? [])
                {
                    if ((string?)citation?["type"] != "container_file_citation") continue;
                    Console.WriteLine($"File citation: {citation}");
                    // Service filenames are POSIX paths, not host OS paths.
                    string name = ((string)citation!["filename"]!).Split('/')[^1];
                    if (!ArtifactNames.Contains(name, StringComparer.Ordinal)) continue;
                    string? id = (string?)citation["file_id"];
                    if ((string?)citation["container_id"] != container || string.IsNullOrEmpty(id))
                        throw new InvalidOperationException("Artifact citation references wrong container or empty file ID.");
                    if (citations.TryGetValue(name, out string? old) && old != id)
                        throw new InvalidOperationException("Conflicting artifact citations.");
                    citations[name] = id;
                }
            }
        if (citations.Count != 2 || citations.Values.Distinct(StringComparer.Ordinal).Count() != 2)
            throw new InvalidOperationException("Missing distinct container-file citations for report.json and attendance-cost.png.");
        if (response["usage"] is not null) Console.WriteLine($"Actual usage: {response["usage"]}");
        return citations;
    }

    public static void VerifyReport(byte[] content)
    {
        if (content.Length > 1_000_000) throw new InvalidOperationException("Downloaded report is too large.");
        using var actual = JsonDocument.Parse(new UTF8Encoding(false, true).GetString(content));
        using var expected = JsonDocument.Parse(Expected);
        if (!Exact(actual.RootElement, expected.RootElement))
            throw new InvalidOperationException("Downloaded report failed exact synthetic attendance/cost verification.");
    }
    private static bool Exact(JsonElement actual, JsonElement expected)
    {
        if (actual.ValueKind != expected.ValueKind) return false;
        switch (actual.ValueKind)
        {
            case JsonValueKind.Object:
                var fields = actual.EnumerateObject().ToArray();
                var wanted = expected.EnumerateObject().ToArray();
                return fields.Length == wanted.Length && fields.Select(x => x.Name).Distinct(StringComparer.Ordinal).Count() == fields.Length &&
                    wanted.All(x => actual.TryGetProperty(x.Name, out var value) && Exact(value, x.Value));
            case JsonValueKind.Array:
                return actual.GetArrayLength() == expected.GetArrayLength() &&
                    actual.EnumerateArray().Zip(expected.EnumerateArray()).All(x => Exact(x.First, x.Second));
            case JsonValueKind.Number:
                return actual.TryGetInt64(out long number) && number == expected.GetInt64();
            case JsonValueKind.String: return actual.GetString() == expected.GetString();
            default: return false;
        }
    }

    public static uint Crc(ReadOnlySpan<byte> data)
    {
        uint crc = uint.MaxValue;
        foreach (byte value in data)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++) crc = (crc >> 1) ^ ((crc & 1) == 1 ? 0xedb88320u : 0u);
        }
        return ~crc;
    }
    public static void VerifyPng(byte[] content)
    {
        if (content.Length > 10_000_000 || !content.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
            throw new InvalidOperationException("Downloaded chart is not a PNG or is too large.");
        int offset = 8, rowBytes = 0, height = 0;
        bool first = true, ended = false, hasData = false, dataEnded = false;
        using var compressed = new MemoryStream();
        while (offset + 12 <= content.Length)
        {
            uint size = BinaryPrimitives.ReadUInt32BigEndian(content.AsSpan(offset, 4));
            if (size > content.Length - offset - 12) throw new InvalidOperationException("Truncated PNG chart.");
            int length = (int)size;
            var chunk = content.AsSpan(offset + 4, length + 4);
            string kind = Encoding.ASCII.GetString(chunk[..4]);
            var data = chunk[4..];
            if (Crc(chunk) != BinaryPrimitives.ReadUInt32BigEndian(content.AsSpan(offset + 8 + length, 4)))
                throw new InvalidOperationException("PNG chart checksum failed.");
            if (first)
            {
                if (kind != "IHDR" || length != 13) throw new InvalidOperationException("Invalid PNG header.");
                uint width = BinaryPrimitives.ReadUInt32BigEndian(data[..4]);
                uint h = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(4, 4));
                if (width is < 64 or > 4096 || h is < 64 or > 4096) throw new InvalidOperationException("PNG dimensions out of bounds.");
                if (data[8] != 8 || data[9] is not (2 or 6) || data[10] != 0 || data[11] != 0 || data[12] != 0)
                    throw new InvalidOperationException("Expected noninterlaced 8-bit RGB/RGBA PNG.");
                height = (int)h; rowBytes = 1 + (int)width * (data[9] == 2 ? 3 : 4);
            }
            else if (kind == "IHDR") throw new InvalidOperationException("Duplicate PNG header.");
            first = false;
            if (kind == "IDAT")
            {
                if (dataEnded) throw new InvalidOperationException("Nonconsecutive PNG image data.");
                hasData = true;
                compressed.Write(data);
            }
            else if (hasData) dataEnded = true;
            offset += length + 12;
            if (kind == "IEND")
            {
                if (length != 0) throw new InvalidOperationException("Invalid PNG end chunk.");
                ended = true; break;
            }
            if (kind is not ("IHDR" or "IDAT" or "PLTE") && char.IsUpper(kind[0]))
                throw new InvalidOperationException("Unknown critical PNG chunk.");
        }
        if (!ended || !hasData || offset != content.Length) throw new InvalidOperationException("Incomplete PNG chart.");
        byte[] encoded = compressed.ToArray();
        if (encoded.Length < 6 || (encoded[0] & 15) != 8 || (encoded[0] >> 4) > 7 ||
            ((encoded[0] << 8) + encoded[1]) % 31 != 0 || (encoded[1] & 32) != 0)
            throw new InvalidOperationException("Invalid PNG zlib header.");
        using var source = new SingleByteStream(encoded);
        using var decoder = new ZLibStream(source, CompressionMode.Decompress, true);
        byte[] row = new byte[rowBytes];
        uint a = 1, b = 0;
        for (int y = 0; y < height; y++)
        {
            decoder.ReadExactly(row);
            if (row[0] > 4) throw new InvalidOperationException("Invalid PNG scanline filter.");
            foreach (byte value in row) { a = (a + value) % 65521; b = (b + a) % 65521; }
        }
        if (decoder.ReadByte() != -1 || source.Position != source.Length ||
            ((b << 16) | a) != BinaryPrimitives.ReadUInt32BigEndian(encoded.AsSpan(encoded.Length - 4)))
            throw new InvalidOperationException("Invalid PNG image scanlines or compressed trailer.");
    }

    public static async Task<JsonObject> UploadSkill(AnalystRest api, string name, byte[] package,
        Func<double>? now = null, Func<TimeSpan, Task>? delay = null, double timeout = 180)
    {
        now ??= () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        delay ??= time => Task.Delay(time);
        double deadline = now() + timeout;
        while (true)
        {
            try
            {
                using var form = new MultipartFormDataContent();
                form.Add(new ByteArrayContent(package), "files", "csv-analyst.zip");
                return await api.Json("POST", $"skills/{name}/versions?api-version=v1", form, true);
            }
            catch (AnalystHttpException ex) when (ex.IsProjectNotFound && now() < deadline)
            {
                Console.WriteLine("Project is not ready; retrying the initial skill upload.");
                await delay(TimeSpan.FromSeconds(Math.Max(0, Math.Min(15, deadline - now()))));
            }
        }
    }

    public static async Task Demonstrate(AnalystRest api, string deployment, bool saveArtifacts = false,
        string? artifactRoot = null)
    {
        string runId = Guid.NewGuid().ToString("N"), name = $"csv-analyst-{runId}";
        var (package, expected) = SkillPackage(name);
        var cleanup = new Stack<(string Label, Func<Task> Delete)>();
        Exception? primary = null;
        try
        {
            var skill = await UploadSkill(api, name, package);
            cleanup.Push(($"skill {name}", () => api.Delete($"skills/{name}?api-version=v1", true)));
            string version = (string)skill["version"]!;
            Console.WriteLine($"Uploaded skill {name} version {version}");
            string instructions = DownloadedInstructions(await api.Bytes(
                $"skills/{name}/versions/{AnalystRest.Segment(version)}/content?api-version=v1", 1_000_000, true), expected);
            Console.WriteLine($"Byte-verified pinned skill {version}; application-managed instruction injection.");
            using var csvForm = new MultipartFormDataContent();
            csvForm.Add(new StringContent("assistants"), "purpose");
            var csv = new ByteArrayContent(Encoding.UTF8.GetBytes(Csv));
            csv.Headers.ContentType = new("text/csv");
            csvForm.Add(csv, "file", $"attendance-{runId}.csv");
            var uploaded = await api.Json("POST", "openai/v1/files", csvForm);
            string inputId = (string)uploaded["id"]!;
            cleanup.Push(($"input file {inputId}", () => api.Delete($"openai/v1/files/{AnalystRest.Segment(inputId)}")));
            Console.WriteLine($"Uploaded synthetic CSV: {inputId}");
            var container = await api.Post("openai/v1/containers", new()
            {
                ["name"] = $"analyst-{runId}", ["file_ids"] = new JsonArray(inputId),
                ["expires_after"] = new JsonObject { ["anchor"] = "last_active_at", ["minutes"] = 20 }
            });
            string containerId = (string)container["id"]!;
            string containerPath = $"openai/v1/containers/{AnalystRest.Segment(containerId)}";
            cleanup.Push(($"container {containerId}", () => api.Delete(containerPath)));
            Console.WriteLine($"Native sandbox: {containerId}");
            string agentName = $"data-analyst-{runId}";
            var agent = await api.Post($"agents/{agentName}/versions?api-version=v1", new()
            {
                ["definition"] = new JsonObject
                {
                    ["kind"] = "prompt", ["model"] = deployment, ["instructions"] = instructions,
                    ["tools"] = new JsonArray(new JsonObject { ["type"] = "code_interpreter", ["container"] = containerId })
                }
            });
            string agentVersion = (string)agent["version"]!;
            cleanup.Push(($"agent {agentName}/{agentVersion}", () => api.Delete($"agents/{agentName}/versions/{AnalystRest.Segment(agentVersion)}?api-version=v1")));
            Console.WriteLine($"Agent {agentName} version {agentVersion}");
            var response = await api.Post("openai/v1/responses", new()
            {
                ["input"] = "Analyze the attached synthetic attendance CSV. Follow the CSV analyst skill " +
                    "to execute Python. After saving both files, print CSV_ANALYSIS_EXECUTED in " +
                    "the Code Interpreter execution log using Python, and only then provide " +
                    "the downloadable report and chart with citations.",
                ["agent_reference"] = new JsonObject { ["name"] = agentName, ["version"] = agentVersion, ["type"] = "agent_reference" },
                ["tool_choice"] = "required", ["include"] = new JsonArray("code_interpreter_call.outputs")
            });
            string responseId = (string)response["id"]!;
            cleanup.Push(($"response {responseId}", () => api.Delete($"openai/v1/responses/{AnalystRest.Segment(responseId)}")));
            var citations = ExecutionCitations(response, containerId);
            var artifacts = new Dictionary<string, byte[]>();
            foreach (var (filename, id) in citations)
                artifacts[filename] = await api.Bytes($"{containerPath}/files/{AnalystRest.Segment(id)}/content",
                    filename == "report.json" ? 1_000_000 : 10_000_000);
            VerifyReport(artifacts["report.json"]);
            VerifyPng(artifacts["attendance-cost.png"]);
            Console.WriteLine("Downloaded report verified: 6 rows; 55 attendance instances; 95000 cents.");
            Console.WriteLine(Encoding.UTF8.GetString(artifacts["report.json"]));
            foreach (var (filename, content) in artifacts)
                Console.WriteLine($"Downloaded {filename}: {content.Length} bytes; SHA256={Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant()}");
            if (saveArtifacts)
            {
                string destination = Path.Combine(artifactRoot ?? Here(), ".azure", "artifacts", runId);
                if (Directory.Exists(destination)) throw new IOException("Artifact directory already exists.");
                Directory.CreateDirectory(destination);
                foreach (var (filename, content) in artifacts)
                {
                    using var output = new FileStream(Path.Combine(destination, filename), FileMode.CreateNew);
                    await output.WriteAsync(content);
                }
                Console.WriteLine($"Saved verified user artifacts: {destination}");
            }
        }
        catch (Exception ex) { primary = ex; throw; }
        finally { await Cleanup(cleanup, primary); }
    }
    public static async Task Cleanup(Stack<(string Label, Func<Task> Delete)> cleanup, Exception? primary)
    {
        List<string> failures = [];
        while (cleanup.TryPop(out var task))
        {
            try { await task.Delete(); Console.WriteLine($"Deleted {task.Label}"); }
            catch (Exception ex) { failures.Add(task.Label); Console.Error.WriteLine($"Cleanup failed for {task.Label}: {ex.Message}"); }
        }
        if (primary is null && failures.Count > 0) throw new InvalidOperationException($"Cleanup incomplete; remove manually: {string.Join(", ", failures)}");
    }
}

public sealed class AnalystHttpException(HttpStatusCode status, string body)
    : HttpRequestException($"HTTP {(int)status}: {body}", null, status)
{
    public bool IsProjectNotFound
    {
        get
        {
            if (StatusCode != HttpStatusCode.NotFound) return false;
            try
            {
                var error = JsonNode.Parse(body)?["error"];
                return (string?)error?["code"] == "NotFound" && (string?)error?["message"] == "Project not found";
            }
            catch (JsonException) { return false; }
        }
    }
}

public sealed class AnalystRest(HttpClient http, string endpoint, Func<Task<string>> token)
{
    public static string Segment(string value) => Uri.EscapeDataString(value);
    private async Task<HttpResponseMessage> Send(HttpRequestMessage request, CancellationToken ct)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await token());
        var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
        {
            string body = await response.Content.ReadAsStringAsync(ct);
            var status = response.StatusCode;
            response.Dispose();
            throw new AnalystHttpException(status, body);
        }
        return response;
    }
    private HttpRequestMessage Request(string method, string path, HttpContent? content, bool skills)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), endpoint.TrimEnd('/') + "/" + path) { Content = content };
        if (skills) request.Headers.Add("Foundry-Features", "Skills=V1Preview");
        return request;
    }
    public async Task<JsonObject> Json(string method, string path, HttpContent? content = null, bool skills = false)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));
        using var request = Request(method, path, content, skills);
        using var response = await Send(request, timeout.Token);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(timeout.Token))!.AsObject();
    }
    public Task<JsonObject> Post(string path, JsonObject body) => Json("POST", path, new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"));
    public async Task<byte[]> Bytes(string path, int limit, bool skills = false)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));
        using var request = Request("GET", path, null, skills);
        if (skills) request.Headers.Accept.ParseAdd("application/zip");
        using var response = await Send(request, timeout.Token);
        if (response.Content.Headers.ContentLength > limit) throw new InvalidOperationException("Download exceeds size limit.");
        using var source = await response.Content.ReadAsStreamAsync(timeout.Token);
        using var memory = new MemoryStream();
        byte[] buffer = new byte[8192];
        int count;
        while ((count = await source.ReadAsync(buffer, timeout.Token)) > 0)
        {
            if (memory.Length + count > limit) throw new InvalidOperationException("Download exceeds size limit.");
            memory.Write(buffer, 0, count);
        }
        return memory.ToArray();
    }
    public async Task Delete(string path, bool skills = false)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));
        using var request = Request("DELETE", path, null, skills);
        using var response = await Send(request, timeout.Token);
    }
}

// Prevent inflater read-ahead from concealing trailing compressed bytes.
public sealed class SingleByteStream(byte[] bytes) : MemoryStream(bytes)
{
    public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(1, count));
    public override int Read(Span<byte> buffer) => base.Read(buffer[..Math.Min(1, buffer.Length)]);
}
