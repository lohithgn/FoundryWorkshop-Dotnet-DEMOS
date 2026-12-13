#!/usr/bin/env dotnet
#:property TargetFramework=net10.0
#:property JsonSerializerIsReflectionEnabledByDefault=true
#:package Azure.Identity@1.21.0
#:package Azure.AI.Projects.Agents@3.0.0-beta.6
#:package Azure.AI.Extensions.OpenAI@3.0.0-beta.6
#:include HostedCore.cs
#:include PublicationCli.cs

using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Azure.Identity;
using Azure.AI.Projects.Agents;
using System.ClientModel.Primitives;

await HostedDemo.RunAsync(args);

static class HostedDemo
{
    static readonly string State = Path.Combine(Environment.CurrentDirectory, ".azure");
    const string Name = "hosted-workshop-pricer";

    static JsonElement ReadOutputs()
    {
        var path = Path.Combine(State, "deployment.json");
        if (!File.Exists(path)) throw new InvalidOperationException("Deploy this lab first with deploy_lab.cs.");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var outputs = document.RootElement.TryGetProperty("outputs", out var nested) ? nested : document.RootElement;
        return outputs.Clone();
    }

    static void Save(string name, object data)
    {
        Directory.CreateDirectory(State);
        var path = Path.Combine(State, name);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }) + "\n");
        File.Move(temporary, path, true);
    }

    static string Output(JsonElement outputs, string name)
    {
        var value = outputs.GetProperty(name);
        return value.ValueKind == JsonValueKind.Object ? value.GetProperty("value").GetString()! : value.GetString()!;
    }

    static async Task<string> TokenAsync(string scope, CancellationToken cancellationToken = default)
    {
        var credential = new AzureCliCredential();
        return (await credential.GetTokenAsync(new Azure.Core.TokenRequestContext([scope]), cancellationToken)).Token;
    }

    static async Task<JsonElement> InvokeAsync(int attendees, string session, CancellationToken cancellationToken = default)
    {
        if (attendees is < 1 or > 20) throw new ArgumentException("attendees must be an integer from 1 to 20");
        HostedAgent.HostedCore.ValidateSession(session);
        var endpoint = Output(ReadOutputs(), "projectEndpoint").TrimEnd('/');
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(240) };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync("https://ai.azure.com/.default", cancellationToken));
        using var body = new StringContent(JsonSerializer.Serialize(new { attendees }), Encoding.UTF8, "application/json");
        using var response = await client.PostAsync($"{endpoint}/agents/{Name}/endpoint/protocols/invocations?api-version=v1&agent_session_id={Uri.EscapeDataString(session)}", body, cancellationToken);
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        var result = document.RootElement.Clone();
        HostedAgent.HostedCore.ValidateInvocation(result, attendees);
        return result;
    }

    static async Task<JsonElement> QueryTracesAsync(JsonElement outputs, IReadOnlyList<string> traces, CancellationToken ct)
    {
        if (traces.Count == 0 || traces.Any(id => !Regex.IsMatch(id, @"\A[a-f0-9]{32}\z")))
            throw new ArgumentException("Expected actual 32-character hexadecimal trace IDs");
        var ids = string.Join(", ", traces.Select(id => JsonSerializer.Serialize(id)));
        var query = $"union isfuzzy=true AppRequests, AppDependencies, AppTraces\n| where TimeGenerated > ago(2h)\n| where OperationId in ({ids})\n| project TimeGenerated, OperationId, Name=column_ifexists(\"Name\", \"\"), Properties, DurationMs=column_ifexists(\"DurationMs\", real(null))\n| take 200";
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync("https://api.loganalytics.io/.default", ct));
        using var response = await client.PostAsJsonAsync($"https://api.loganalytics.azure.com/v1/workspaces/{Output(outputs, "workspaceId")}/query", new { query }, ct);
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        if (document.RootElement.TryGetProperty("error", out var error))
            throw new InvalidOperationException($"Telemetry query returned an error: {error}");
        return document.RootElement.Clone();
    }

    static async Task<JsonElement> LiveTestAsync(CancellationToken ct)
    {
        var outputs = ReadOutputs();
        var session = "live-" + Guid.NewGuid().ToString("N");
        var report = new Dictionary<string, object?> { ["started_at"] = DateTimeOffset.UtcNow, ["passed"] = false };
        try
        {
            var first = await InvokeAsync(3, session, ct);
            var second = await InvokeAsync(4, session, ct);
            var separate = await InvokeAsync(2, "live-" + Guid.NewGuid().ToString("N"), ct);
            if (first.GetProperty("state").GetProperty("visits").GetInt32() != 1
                || second.GetProperty("state").GetProperty("visits").GetInt32() != 2
                || first.GetProperty("state").GetProperty("marker").GetString() != second.GetProperty("state").GetProperty("marker").GetString()
                || separate.GetProperty("state").GetProperty("visits").GetInt32() != 1
                || separate.GetProperty("state").GetProperty("marker").GetString() == first.GetProperty("state").GetProperty("marker").GetString())
                throw new InvalidOperationException("Hosted session persistence/isolation gate failed.");
            var invocations = new[] { first, second, separate };
            report["invocations"] = invocations;
            var ids = invocations.Select(x => x.GetProperty("trace_id").GetString()!).ToArray();
            var deadline = DateTimeOffset.UtcNow.AddMinutes(15);
            while (true)
            {
                var traces = await QueryTracesAsync(outputs, ids, ct);
                var rows = traces.TryGetProperty("tables", out var tables) && tables.GetArrayLength() > 0
                    ? tables[0].GetProperty("rows").EnumerateArray().ToArray()
                    : [];
                if (ids.All(id => rows.Any(row => row[1].GetString() == id && row[2].GetString() is { Length: > 0 })))
                {
                    report["telemetry"] = traces;
                    report["passed"] = true;
                    break;
                }
                if (DateTimeOffset.UtcNow >= deadline) throw new TimeoutException("No hosted-agent telemetry ingested within 15 minutes.");
                Console.WriteLine("Waiting for real hosted-agent trace ingestion...");
                await Task.Delay(TimeSpan.FromSeconds(20), ct);
            }
            return JsonSerializer.SerializeToElement(report);
        }
        finally { Save("live-report.json", report); }
    }

    static async Task PublishAsync(CancellationToken ct)
    {
        var outputs = ReadOutputs();
        var tag = DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmss") + "-" + Guid.NewGuid().ToString("N")[..8];
        var image = Output(outputs, "registryServer") + "/workshop-agent:" + tag;
        await RunAzAsync(ct, "acr", "build", "--registry", Output(outputs, "registryName"),
            "--image", "workshop-agent:" + tag, "--platform", "linux/amd64",
            "--file", "runtime/Dockerfile.net10", Environment.CurrentDirectory);
        var endpoint = Output(outputs, "projectEndpoint");
        var agents = new AgentAdministrationClient(new Uri(endpoint), new AzureCliCredential());
        var definition = new HostedAgentDefinition("1", "2Gi")
        {
            ContainerConfiguration = new ContainerConfiguration(image)
        };
        definition.Versions.Add(new ProtocolVersionRecord(ProjectsAgentProtocol.Invocations, "2.0.0"));
        definition.EnvironmentVariables["MODEL_DEPLOYMENT_NAME"] = Output(outputs, "deployment");
        definition.EnvironmentVariables["OTEL_TRACES_SAMPLER"] = "always_on";
        definition.EnvironmentVariables["OTEL_INSTRUMENTATION_GENAI_CAPTURE_MESSAGE_CONTENT"] = "false";
        var version = (await agents.CreateAgentVersionAsync(Name, new ProjectsAgentVersionCreationOptions(definition),
            cancellationToken: ct)).Value;
        var record = new Dictionary<string, object?>
        {
            ["name"] = Name, ["version"] = version.Version, ["image"] = image, ["project_endpoint"] = endpoint
        };
        Save("agent.json", record);
        var deadline = DateTimeOffset.UtcNow.AddMinutes(20);
        while (true)
        {
            version = (await agents.GetAgentVersionAsync(Name, version.Version, ct)).Value;
            var status = version.Status.ToString();
            Console.WriteLine($"Hosted version {version.Version}: {status}");
            if (status == "active") break;
            if (status == "failed") throw new InvalidOperationException("Hosted provisioning failed.");
            if (DateTimeOffset.UtcNow >= deadline) throw new TimeoutException("Hosted provisioning timed out.");
            await Task.Delay(TimeSpan.FromSeconds(10), ct);
        }
        var principal = version.InstanceIdentity?.PrincipalId;
        if (string.IsNullOrWhiteSpace(principal)) throw new InvalidOperationException("The hosted version has no service-created agent identity.");
        record["agent_identity"] = JsonDocument.Parse(ModelReaderWriter.Write(version.InstanceIdentity!).ToString()).RootElement.Clone();
        await RunAzAsync(ct, "role", "assignment", "create", "--assignee-object-id", principal,
            "--assignee-principal-type", "ServicePrincipal", "--role", "Monitoring Metrics Publisher",
            "--scope", Output(outputs, "applicationInsightsResourceId"), "-o", "none");
        var route = new AgentEndpointConfiguration
        {
            VersionSelector = new([new FixedRatioVersionSelectionRule(version.Version, 100)]),
            ProtocolConfiguration = new() { Invocations = new() }
        };
        await agents.PatchAgentAsync(Name, new PatchAgentOptions { AgentEndpoint = route }, ct);
        var resource = (await agents.GetAgentAsync(Name, ct)).Value;
        if (resource.AgentEndpoint?.VersionSelector?.VersionSelectionRules?.FirstOrDefault()?.AgentVersion != version.Version)
            throw new InvalidOperationException("Hosted endpoint read-back did not select the published version.");
        record["resource"] = JsonDocument.Parse(ModelReaderWriter.Write(resource).ToString()).RootElement.Clone();
        Save("agent.json", record);
        Console.WriteLine(JsonSerializer.Serialize(record, new JsonSerializerOptions { WriteIndented = true }));
    }

    static async Task RunAzAsync(CancellationToken ct, params string[] arguments)
    {
        using var state = JsonDocument.Parse(File.ReadAllText(Path.Combine(State, "deployment.json")));
        var subscription = state.RootElement.GetProperty("subscription").GetString()!;
        var start = PublicationCli.CreateStart(subscription, arguments);
        using var process = System.Diagnostics.Process.Start(start) ?? throw new InvalidOperationException("Could not start Azure CLI.");
        await process.WaitForExitAsync(ct);
        if (process.ExitCode != 0) throw new InvalidOperationException($"az {arguments[0]} {arguments[1]} failed.");
    }

    public static async Task RunAsync(string[] args)
    {
        if (args.Length > 1 || args.Any(arg => arg is not ("--help" or "-h" or "--publish" or "--live-test")))
            throw new ArgumentException("Expected one of --publish, --live-test, or --help.");
        if (args.Contains("--help") || args.Contains("-h"))
        {
            Console.WriteLine("Usage: dotnet run --file demo.cs -- [--publish | --live-test]");
            return;
        }
        if (args.Contains("--publish")) { await PublishAsync(CancellationToken.None); return; }
        var manifestPath = Path.Combine(State, "agent.json");
        using var manifest = File.Exists(manifestPath) ? JsonDocument.Parse(File.ReadAllText(manifestPath)) : null;
        if (manifest is null || !manifest.RootElement.TryGetProperty("resource", out _) ||
            manifest.RootElement.GetProperty("project_endpoint").GetString() != Output(ReadOutputs(), "projectEndpoint"))
            await PublishAsync(CancellationToken.None);
        Console.WriteLine(JsonSerializer.Serialize(await LiveTestAsync(CancellationToken.None), new JsonSerializerOptions { WriteIndented = true }));
    }

}
