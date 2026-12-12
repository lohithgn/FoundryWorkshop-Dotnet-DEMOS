#!/usr/bin/env dotnet
#:property TargetFramework=net10.0
#:property StartupObject=AnalystTests
#:package Azure.Identity@1.17.1
#:include demo.cs

using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

public static class AnalystTests
{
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
    static Task Reject(Action action, string? contains = null) => Reject(() => { action(); return Task.CompletedTask; }, contains);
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
    static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);
    public static JsonObject Response() => JsonNode.Parse("""
        {"id":"resp-test","status":"completed","usage":{"total_tokens":123},"output":[
          {"type":"code_interpreter_call","id":"ci-test","container_id":"cntr-test","status":"completed",
           "code":"print('CSV_ANALYSIS_EXECUTED')","outputs":[{"type":"logs","logs":"CSV_ANALYSIS_EXECUTED\n"}]},
          {"type":"message","content":[{"type":"output_text","text":"55 attendance instances, 95000 cents.",
           "annotations":[
             {"type":"container_file_citation","container_id":"cntr-test","file_id":"cfile-report","filename":"/mnt/data/report.json"},
             {"type":"container_file_citation","container_id":"cntr-test","file_id":"cfile-chart","filename":"attendance-cost.png"}
           ]}]}]}
        """)!.AsObject();
    public static byte[] Png(byte filter = 0, bool trailingCompressed = false, bool shortRows = false)
    {
        // Offline validator fixture only; the production demo never creates replacement charts.
        using var image = new MemoryStream();
        for (int y = 0; y < (shortRows ? 63 : 64); y++)
        {
            image.WriteByte(filter);
            for (int x = 0; x < 64; x++) image.Write([(byte)y, 100, 200]);
        }
        using var encoded = new MemoryStream();
        using (var zlib = new ZLibStream(encoded, CompressionLevel.Optimal, true)) zlib.Write(image.ToArray());
        if (trailingCompressed) encoded.WriteByte(42);
        byte[] header = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(0, 4), 64);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4, 4), 64);
        header[8] = 8; header[9] = 2;
        return BuildPng(header, encoded.ToArray());
    }
    static byte[] BuildPng(byte[] header, byte[] encoded)
    {
        using var png = new MemoryStream();
        png.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        void Chunk(string kind, byte[] data)
        {
            byte[] size = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(size, (uint)data.Length);
            png.Write(size);
            byte[] body = Utf8(kind).Concat(data).ToArray();
            png.Write(body);
            BinaryPrimitives.WriteUInt32BigEndian(size, AnalystDemo.Crc(body));
            png.Write(size);
        }
        Chunk("IHDR", header); Chunk("IDAT", encoded); Chunk("IEND", []);
        return png.ToArray();
    }
    static AnalystRest Api(HttpClient http) => new(http, "https://offline.invalid/api/projects/p", () => Task.FromResult("offline-token"));
    static HttpResponseMessage Json(JsonObject value) => new(HttpStatusCode.OK)
        { Content = new StringContent(value.ToJsonString(), Encoding.UTF8, "application/json") };

    public static async Task<int> Main()
    {
        await Test("help and malformed arguments never request auth/live operations", async () =>
        {
            int calls = 0;
            Task Live(AnalystDemo.Options _) { calls++; throw new Exception("LIVE MUST NOT RUN"); }
            Check(await AnalystDemo.Run(["--help"], Live, _ => null) == 0);
            foreach (string[] args in new string[][] { [], ["--unknown"], ["--deployment"], ["--project-endpoint", "http://bad"],
                ["--project-endpoint", "https://x", "--deployment", " "], ["--save-artifacts=yes"],
                ["--project-endpoint", "https://user:pass@x"], ["--project-endpoint", "https://x#fragment"],
                ["--deployment", "--save-artifacts"] })
                Check(await AnalystDemo.Run(args, Live, _ => null) == 2);
            Check(calls == 0);
            var options = AnalystDemo.Parse(["--save-artifacts"], key => key == "FOUNDRY_PROJECT_ENDPOINT" ? "https://x/" : null)!;
            Check(options.Endpoint == "https://x" && options.Deployment == "gpt-4.1-mini" && options.SaveArtifacts);
            options = AnalystDemo.Parse(["--deployment=chosen"], key => key switch
                { "FOUNDRY_PROJECT_ENDPOINT" => "https://x", "AZURE_OPENAI_DEPLOYMENT" => "env-model", _ => null })!;
            Check(options.Deployment == "chosen" && !options.SaveArtifacts);
        });
        await Test("pinned skill ZIP roundtrip rejects tampering and extra files", async () =>
        {
            string path = Path.Combine(AnalystDemo.Here(), "skills", "csv-analyst", "SKILL.md");
            string before = File.ReadAllText(path);
            var (package, content) = AnalystDemo.SkillPackage("csv-analyst-test");
            string text = AnalystDemo.DownloadedInstructions(package, content);
            Check(text.Contains("name: csv-analyst-test\n") && text.Contains("CSV-ANALYST-V1"));
            Check(File.ReadAllText(path) == before);
            await Reject(() => AnalystDemo.DownloadedInstructions(package, content.Concat(new byte[] { 1 }).ToArray()), "differs");
            byte[] changed = content.ToArray(); changed[0] ^= 1;
            await Reject(() => AnalystDemo.DownloadedInstructions(package, changed), "differs");
            using var memory = new MemoryStream();
            using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true))
            {
                using (var file = zip.CreateEntry("SKILL.md").Open()) file.Write(content);
                zip.CreateEntry("run.py");
            }
            await Reject(() => AnalystDemo.DownloadedInstructions(memory.ToArray(), content), "exactly one");
        });
        await Test("independent oracle agrees with input fixture without being sent to service", () =>
        {
            var rows = AnalystDemo.Csv.TrimEnd().Split('\n').Skip(1).Select(x => x.Split(',')).ToArray();
            Check(rows.Length == 6 && rows.Sum(x => int.Parse(x[2])) == 55 && rows.Sum(x => int.Parse(x[3])) == 95000);
            foreach (var group in rows.GroupBy(x => x[0]))
            {
                Check(group.Sum(x => int.Parse(x[2])) == (group.Key == "Agents" ? 25 : 30));
                Check(group.Sum(x => int.Parse(x[3])) == (group.Key == "Agents" ? 50000 : 45000));
            }
            return Task.CompletedTask;
        });
        await Test("strict report content rejects duplicate keys, wrong totals, types and structure", async () =>
        {
            AnalystDemo.VerifyReport(Utf8(AnalystDemo.Expected));
            List<byte[]> variants = [Utf8("{}"), Utf8("[]"), Utf8("not json"), [255], new byte[1_000_001],
                Utf8(AnalystDemo.Expected.Replace("\"row_count\":6", "\"row_count\":6.0")),
                Utf8(AnalystDemo.Expected.Replace("\"row_count\":6", "\"row_count\":6e0")),
                Utf8(AnalystDemo.Expected.Replace("\"row_count\":6", "\"row_count\":true")),
                Utf8(AnalystDemo.Expected.Replace("\"row_count\":6", "\"row_count\":0,\"row_count\":6")),
                Utf8(AnalystDemo.Expected.Replace("\"attendees\":25", "\"attendees\":0,\"attendees\":25")),
                Utf8(AnalystDemo.Expected.Replace("95000", "95001"))];
            foreach (string key in JsonNode.Parse(AnalystDemo.Expected)!.AsObject().Select(x => x.Key))
            {
                var report = JsonNode.Parse(AnalystDemo.Expected)!.AsObject(); report.Remove(key);
                variants.Add(Utf8(report.ToJsonString()));
            }
            var extra = JsonNode.Parse(AnalystDemo.Expected)!.AsObject(); extra["extra"] = 1;
            variants.Add(Utf8(extra.ToJsonString()));
            foreach (var bytes in variants) await Reject(() => AnalystDemo.VerifyReport(bytes));
        });
        await Test("PNG validates actual compressed scanlines and rejects corrupt/truncated/unsafe data", async () =>
        {
            byte[] valid = Png();
            AnalystDemo.VerifyPng(valid);
            var corrupt = valid.ToArray(); corrupt[40] ^= 1;
            foreach (byte[] bytes in new[] { Utf8("not png"), valid[..^12], valid.Concat(new byte[] { 0 }).ToArray(),
                corrupt, Png(filter: 5), Png(shortRows: true), Png(trailingCompressed: true) })
                await Reject(() => AnalystDemo.VerifyPng(bytes));
            byte[] header = new byte[13];
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(0, 4), 5000);
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4, 4), 64);
            header[8] = 8; header[9] = 2;
            await Reject(() => AnalystDemo.VerifyPng(BuildPng(header, [1, 2, 3])), "dimensions");
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(0, 4), 64);
            header[12] = 1;
            await Reject(() => AnalystDemo.VerifyPng(BuildPng(header, [1, 2, 3])), "noninterlaced");
            header[12] = 0;
            await Reject(() => AnalystDemo.VerifyPng(BuildPng(header, [1, 2, 3])), "zlib");
        });
        await Test("requires successful native execution, correct sandbox and real distinct citations", async () =>
        {
            Check(AnalystDemo.ExecutionCitations(Response(), "cntr-test").Count == 2);
            foreach (string variant in new[] { "incomplete", "failed", "no-call", "failed-call", "foreign", "no-code",
                "no-logs", "no-marker", "missing", "conflict", "citation-container", "empty-id", "alias", "wrong-filename" })
            {
                var response = Response();
                var outputs = response["output"]!.AsArray();
                var call = outputs[0]!.AsObject();
                var annotations = outputs[1]!["content"]![0]!["annotations"]!.AsArray();
                switch (variant)
                {
                    case "incomplete": case "failed": response["status"] = variant; break;
                    case "no-call": outputs.RemoveAt(0); break;
                    case "failed-call": call["status"] = "failed"; break;
                    case "foreign": call["container_id"] = "cntr-foreign"; break;
                    case "no-code": call["code"] = ""; break;
                    case "no-logs": call["outputs"] = null; break;
                    case "no-marker": call["outputs"]![0]!["logs"] = "prose only"; break;
                    case "missing": annotations.RemoveAt(0); break;
                    case "conflict":
                        var conflict = annotations[0]!.DeepClone(); conflict["file_id"] = "other";
                        annotations.Add(conflict); break;
                    case "citation-container": annotations[0]!["container_id"] = "cntr-foreign"; break;
                    case "empty-id": annotations[0]!["file_id"] = ""; break;
                    case "alias": annotations[0]!["file_id"] = "cfile-chart"; break;
                    case "wrong-filename": annotations[0]!["filename"] = "../secret.json"; break;
                }
                await Reject(() => AnalystDemo.ExecutionCitations(response, "cntr-test"));
            }
        });
        await Test("full real HTTP boundary pins skill, uploads CSV, executes, downloads and cleans", async () =>
        {
            var handler = new Workflow();
            using var http = new HttpClient(handler);
            await AnalystDemo.Demonstrate(Api(http), "model");
            handler.AllDeleted();
            Check(handler.Downloads == 2 && handler.ResponseRequests == 1 && handler.PinnedDownload && handler.SeenSkillNames.Count == 1);
        });
        await Test("creation and download failures clean only resources whose creation returned", async () =>
        {
            for (int failure = 1; failure <= 8; failure++)
            {
                var handler = new Workflow { FailAt = failure };
                using var http = new HttpClient(handler);
                await Reject(() => AnalystDemo.Demonstrate(Api(http), "model"), "service unavailable");
                int expected = failure switch { 1 => 0, 2 or 3 => 1, 4 => 2, 5 => 3, 6 => 4, _ => 5 };
                Check(handler.Deletes.Count == expected, $"Unexpected cleanup count at boundary {failure}");
                Check(handler.ResponseRequests <= 1);
            }
        });
        await Test("failed execution or invalid downloads fail before persistence, then clean all", async () =>
        {
            foreach (string variant in new[] { "execution", "report", "chart", "oversize", "tampered-skill" })
            {
                string root = Path.Combine(AnalystDemo.Here(), ".azure", "offline-test-" + Guid.NewGuid().ToString("N"));
                var handler = new Workflow { Invalid = variant };
                using var http = new HttpClient(handler);
                await Reject(() => AnalystDemo.Demonstrate(Api(http), "model", true, root));
                Check(!Directory.Exists(root), "Invalid artifacts must not create output directories");
                if (variant == "tampered-skill") Check(handler.Deletes.Count == 1);
                else handler.AllDeleted();
                if (variant == "execution") Check(handler.Downloads == 0);
            }
        });
        await Test("optional persistence writes verified bytes only under unique lab-local artifact directory", async () =>
        {
            string root = Path.Combine(AnalystDemo.Here(), ".azure", "offline-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                var handler = new Workflow();
                using var http = new HttpClient(handler);
                await AnalystDemo.Demonstrate(Api(http), "model", true, root);
                string directory = Directory.GetDirectories(Path.Combine(root, ".azure", "artifacts")).Single();
                Check(File.ReadAllBytes(Path.Combine(directory, "report.json")).SequenceEqual(Utf8(AnalystDemo.Expected)));
                Check(File.ReadAllBytes(Path.Combine(directory, "attendance-cost.png")).SequenceEqual(Png()));
                Check(Directory.GetFiles(directory).Length == 2);
                handler.AllDeleted();
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        });
        await Test("cleanup-only errors fail, every delete attempted, original failure preserved", async () =>
        {
            foreach (bool primary in new[] { false, true })
            {
                var handler = new Workflow { FailDeletes = true, Invalid = primary ? "report" : "" };
                using var http = new HttpClient(handler);
                await Reject(() => AnalystDemo.Demonstrate(Api(http), "model"),
                    primary ? "attendance/cost verification" : "Cleanup incomplete");
                handler.AllDeleted();
            }
        });
        await Test("unique cloud names across runs; no inference retries", async () =>
        {
            var handler = new Workflow();
            using var http = new HttpClient(handler);
            await AnalystDemo.Demonstrate(Api(http), "model");
            await AnalystDemo.Demonstrate(Api(http), "model");
            Check(handler.SeenSkillNames.Count == 2 && handler.SeenSkillNames.Distinct().Count() == 2 && handler.ResponseRequests == 2);
        });
        await Test("only initial exact project-not-found is retried and retry budget is bounded", async () =>
        {
            foreach (string variant in new[] { "retry", "message", "code", "status", "timeout", "ambiguous" })
            {
                int attempts = 0, waits = 0;
                double clock = 0;
                using var http = new HttpClient(new Callback(async request =>
                {
                    Check(request.Method == HttpMethod.Post && request.Headers.GetValues("Foundry-Features").Single() == "Skills=V1Preview");
                    byte[] data = await ((MultipartFormDataContent)request.Content!).Single().ReadAsByteArrayAsync();
                    Check(data.SequenceEqual(new byte[] { 1, 2, 3 }));
                    attempts++;
                    if (variant == "ambiguous") throw new TaskCanceledException("uncertain upload");
                    if (attempts == 2 && variant == "retry") return Json(new() { ["version"] = "42" });
                    return new(variant == "status" ? HttpStatusCode.Forbidden : HttpStatusCode.NotFound)
                    {
                        Content = new StringContent(new JsonObject { ["error"] = new JsonObject
                        {
                            ["code"] = variant == "code" ? "Other" : "NotFound",
                            ["message"] = variant == "message" ? "Other resource" : "Project not found"
                        }}.ToJsonString())
                    };
                }));
                Task<JsonObject> Upload() => AnalystDemo.UploadSkill(Api(http), "test", [1, 2, 3],
                    () => clock, time => { waits++; Check(time.TotalSeconds <= 15); clock += time.TotalSeconds; return Task.CompletedTask; },
                    timeout: variant == "timeout" ? 0 : 30);
                if (variant == "retry") Check((string?)(await Upload())["version"] == "42");
                else await Reject(Upload);
                Check(attempts == (variant == "retry" ? 2 : 1) && waits == (variant == "retry" ? 1 : 0));
            }
        });
        Console.WriteLine($"All {passed} offline test groups passed; no authentication or live operations.");
        return 0;
    }
    sealed class Callback(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => send(request);
    }
    sealed class Workflow : HttpMessageHandler
    {
        byte[] package = [];
        int step;
        string? skillName, agentName;
        public int FailAt, Downloads, ResponseRequests;
        public bool FailDeletes, PinnedDownload;
        public string Invalid = "";
        public List<string> Deletes = [], SeenSkillNames = [];
        public void AllDeleted()
        {
            Check(Deletes.Count == 5);
            Check(Deletes[0].EndsWith("/responses/resp-test") && Deletes[1].EndsWith("/versions/7") &&
                Deletes[2].EndsWith("/containers/cntr-test") && Deletes[3].EndsWith("/files/file-input") &&
                Deletes[4].Contains("/skills/csv-analyst-"));
        }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Check(request.Headers.Authorization?.ToString() == "Bearer offline-token");
            string path = request.RequestUri!.AbsolutePath;
            Check(path.StartsWith("/api/projects/p/"));
            if (path.Contains("/skills/"))
                Check(request.RequestUri.Query == "?api-version=v1" && request.Headers.GetValues("Foundry-Features").Single() == "Skills=V1Preview");
            if (path.Contains("/agents/")) Check(request.RequestUri.Query == "?api-version=v1");
            if (request.Method == HttpMethod.Delete)
            {
                Deletes.Add(path);
                if (FailDeletes) throw new IOException("delete forbidden");
                return new(HttpStatusCode.NoContent);
            }
            if (++step == FailAt) throw new IOException("service unavailable");
            if (path.Contains("/skills/") && request.Method == HttpMethod.Post)
            {
                // Reset per-run phase while retaining unique-name evidence.
                step = 1; Downloads = 0;
                if (Deletes.Count > 0) Deletes.Clear();
                skillName = path.Split('/')[5];
                SeenSkillNames.Add(skillName);
                var form = (MultipartFormDataContent)request.Content!;
                Check(form.Single().Headers.ContentDisposition!.Name!.Trim('"') == "files");
                package = await form.Single().ReadAsByteArrayAsync(ct);
                return Json(new() { ["version"] = "42" });
            }
            if (path.Contains("/skills/") && request.Method == HttpMethod.Get)
            {
                Check(path == $"/api/projects/p/skills/{skillName}/versions/42/content");
                Check(request.Headers.Accept.Single().MediaType == "application/zip");
                PinnedDownload = true;
                return new(HttpStatusCode.OK) { Content = new ByteArrayContent(Invalid == "tampered-skill" ? [0] : package) };
            }
            if (path.EndsWith("/openai/v1/files"))
            {
                var form = (MultipartFormDataContent)request.Content!;
                Check(await form.First().ReadAsStringAsync(ct) == "assistants");
                Check((await form.Last().ReadAsByteArrayAsync(ct)).SequenceEqual(Utf8(AnalystDemo.Csv)));
                Check(form.Last().Headers.ContentType?.MediaType == "text/csv");
                return Json(new() { ["id"] = "file-input" });
            }
            if (path.EndsWith("/content"))
            {
                Downloads++;
                Check(path.Contains("/containers/cntr-test/files/"));
                byte[] bytes = path.EndsWith("/cfile-report/content")
                    ? Utf8(Invalid == "report" ? "{}" : AnalystDemo.Expected)
                    : Invalid == "chart" ? Utf8("bad chart") : Png();
                if (Invalid == "oversize") bytes = new byte[10_000_001];
                return new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
            }
            var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!.AsObject();
            if (path.EndsWith("/containers"))
            {
                Check((string?)body["file_ids"]![0] == "file-input" &&
                    (int?)body["expires_after"]!["minutes"] == 20 && (string?)body["expires_after"]!["anchor"] == "last_active_at");
                return Json(new() { ["id"] = "cntr-test" });
            }
            if (path.Contains("/agents/"))
            {
                agentName = path.Split('/')[5];
                var definition = body["definition"]!;
                Check((string?)definition["kind"] == "prompt" && (string?)definition["model"] == "model");
                Check((string?)definition["tools"]![0]!["type"] == "code_interpreter" &&
                    (string?)definition["tools"]![0]!["container"] == "cntr-test");
                string instructions = (string)definition["instructions"]!;
                Check(instructions.Contains("CSV-ANALYST-V1") && instructions.Contains(skillName!) && !instructions.Contains("95000"));
                Check(definition["skills"] is null);
                return Json(new() { ["name"] = agentName, ["version"] = "7" });
            }
            Check(path.EndsWith("/openai/v1/responses"));
            ResponseRequests++;
            Check((string?)body["agent_reference"]!["name"] == agentName && (string?)body["agent_reference"]!["version"] == "7" &&
                (string?)body["agent_reference"]!["type"] == "agent_reference");
            Check((string?)body["tool_choice"] == "required" && (string?)body["include"]![0] == "code_interpreter_call.outputs");
            Check(!body.ToJsonString().Contains("95000") && ((string)body["input"]!).Contains("print CSV_ANALYSIS_EXECUTED"));
            var response = Response();
            if (Invalid == "execution") response["output"]!.AsArray().RemoveAt(0);
            return Json(response);
        }
    }
}
