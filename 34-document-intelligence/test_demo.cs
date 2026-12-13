#:package Azure.Identity@1.17.2
#:property TargetFramework=net10.0
#:property DefineConstants=DEMO_TESTS
#:include demo.cs

using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

var wrapper = File.ReadAllText(Path.Combine("infra", "main.bicep"));
var parameters = JsonNode.Parse(File.ReadAllText(Path.Combine("infra", "main.parameters.json")))!["parameters"]!;
Check(wrapper.Contains("targetScope = 'subscription'") &&
      wrapper.Contains("name: 'rg-foundry-34-document-intelligence-${environmentName}'") &&
      wrapper.Contains("module lab 'resources.bicep'"), "azd subscription wrapper");
Check((string?)parameters["functionLocation"]?["value"] == "${AZURE_FUNCTION_LOCATION=westus2}",
    "azd Function location default");
foreach (var output in new[]
{
    "AZURE_OPENAI_ENDPOINT string = lab.outputs.endpoint",
    "AZURE_OPENAI_DEPLOYMENT string = lab.outputs.deployment",
    "FOUNDRY_PROJECT_ENDPOINT string = lab.outputs.projectEndpoint",
    "FOUNDRY_PROJECT_RESOURCE_ID string = lab.outputs.projectResourceId",
    "WORKSHOP_FUNCTION_RESOURCE_ID string = lab.outputs.functionResourceId",
    "WORKSHOP_TOOL_ENDPOINT string = lab.outputs.toolEndpoint",
    "DOCUMENT_INTELLIGENCE_ENDPOINT string = lab.outputs.documentIntelligenceEndpoint"
})
    Check(wrapper.Contains("output " + output), "azd output " + output);
var azdConfig = File.ReadAllText("azure.yaml");
Check(azdConfig.Contains("postprovision:") &&
      azdConfig.Contains("dotnet run --file ../tools/azd-hooks.cs -- postprovision"),
    "azd deployment record hook");

Check(InvoiceDemo.Expected.Count == 12, "twelve-document corpus");
Check(Directory.GetFiles("samples", "*.pdf").Select(Path.GetFileNameWithoutExtension).Order()
    .SequenceEqual(InvoiceDemo.Expected.Select(p => p.Key).Order()), "PDF corpus matches manifest");
var spec = JsonNode.Parse(File.ReadAllText("openapi.json"))!;
Check(spec["paths"]!["/invoices/{document_id}"]!["get"]!["parameters"]![0]!["schema"]!["enum"]!.AsArray()
    .Select(n => (string)n!).Order().SequenceEqual(InvoiceDemo.Expected.Select(p => p.Key).Order()), "OpenAPI IDs match corpus");
foreach (var (id, _) in InvoiceDemo.Expected)
{
    var extraction = Extraction(id);
    InvoiceDemo.ValidateExtraction(extraction, id);
    var answer = Answer(extraction);
    InvoiceDemo.ValidateAnswer(answer.ToJsonString(), extraction);
    var bad = (JsonObject)answer.DeepClone();
    bad["operation_id"] = "invented";
    Reject(() => InvoiceDemo.ValidateAnswer(bad.ToJsonString(), extraction), "ungrounded answer");
    bad = (JsonObject)answer.DeepClone();
    bad["extra"] = true;
    Reject(() => InvoiceDemo.ValidateAnswer(bad.ToJsonString(), extraction), "extra output");
    var pdf = Encoding.ASCII.GetString(File.ReadAllBytes(Path.Combine("samples", id + ".pdf")));
    Check(pdf.Contains((string)InvoiceDemo.Expected[id]!["invoice_id"]!) &&
          pdf.Contains((string)InvoiceDemo.Expected[id]!["vendor"]!) &&
          pdf.Contains("SYNTHETIC TRAINING DOCUMENT - NOT PAYABLE"), "actual synthetic PDF");
}
foreach (var mutation in new Action<JsonObject>[]
{
    n => n["document_sha256"] = "wrong", n => n["source"] = "fake", n => n["operation_id"] = "",
    n => n["needs_review"] = 0, n => n["currency"] = "EUR", n => n["page_count"] = 2,
    n => n["fields"]!["total"]!["value"] = true, n => n["fields"]!["total"]!["value"] = 999,
    n => n["fields"]!["vendor"]!["confidence"] = 0.79, n => n["fields"]!["vendor"]!["confidence"] = -1,
    n => n["fields"]!["invoice_id"]!["evidence"] = null, n => n["fields"]!["invoice_id"]!["page"] = 2
})
{
    var value = Extraction("clear");
    mutation(value);
    Reject(() => InvoiceDemo.ValidateExtraction(value, "clear"), "invalid extraction");
}
var missing = Extraction("missing-total");
missing["fields"]!["total"]!["value"] = 125.5;
Reject(() => InvoiceDemo.ValidateExtraction(missing, "missing-total"), "missing total not guessed");
var call = JsonNode.Parse("""{"type":"openapi_call","status":"completed","call_id":"call-real","name":"invoice_documents_extract_invoice","arguments":"{\"document_id\":\"clear\"}"}""")!.AsObject();
var result = (JsonObject)call.DeepClone();
result["type"] = "openapi_call_output";
result["output"] = new JsonObject { ["response"] = Extraction("clear").ToJsonString() }.ToJsonString();
var raw = new JsonObject { ["output"] = new JsonArray(call, result) };
InvoiceDemo.ToolExtraction(raw, "clear");
result["call_id"] = "unrelated";
Reject(() => InvoiceDemo.ToolExtraction(raw, "clear"), "mismatched call ID");
Reject(() => InvoiceDemo.ToolExtraction(new JsonObject { ["output"] = new JsonArray() }, "clear"), "missing native call");
var message = JsonNode.Parse("""{"type":"message","status":"completed","content":[{"type":"output_text","text":"answer"}]}""")!;
Check(InvoiceDemo.ResponseText(new JsonObject { ["output"] = new JsonArray(message.DeepClone()) }) == "answer", "final answer text");
Reject(() => InvoiceDemo.ResponseText(new JsonObject { ["output"] = new JsonArray(message.DeepClone(), message.DeepClone()) }), "multiple final messages");
var config = new Dictionary<string, string>
{
    ["deployment"] = "gpt-4.1-mini", ["toolEndpoint"] = "https://offline.invalid/api",
    ["projectResourceId"] = "/subscriptions/test/resourceGroups/test/providers/Microsoft.CognitiveServices/accounts/a/projects/p"
};
var definition = InvoiceDemo.AgentDefinition(config);
Check((string?)definition["tools"]![0]!["openapi"]!["auth"]!["type"] == "project_connection" &&
      !definition.ToJsonString().Contains("credentials"), "key stays in project connection");
Check(!JsonNode.DeepEquals(definition["tools"]![0]!["openapi"]!["spec"]!["servers"], spec["servers"]), "deployed tool URL");
Check(InvoiceDemo.RetryArm(HttpMethod.Post, "/host/default/listkeys?x", HttpStatusCode.BadRequest, "error from host runtime"), "startup retry");
Check(!InvoiceDemo.RetryArm(HttpMethod.Post, "/host/default/listkeys?x", HttpStatusCode.BadRequest, "Invalid resource"), "no arbitrary 400 retry");
using var throttle = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
throttle.Headers.TryAddWithoutValidation("retry-after-ms", "1500");
Check(InvoiceDemo.RetryDelay(throttle) == 1.5, "millisecond retry header");
throttle.Headers.TryAddWithoutValidation("retry-after", "121");
Reject(() => InvoiceDemo.RetryDelay(throttle), "excessive delay");
foreach (var arguments in new[] { new[] { "--typo" }, new[] { "--repetitions" }, new[] { "--repetitions", "--ask-only" }, new[] { "--repetitions", "0" } })
    Check(await InvoiceDemo.Run(arguments) == 2, "invalid CLI fails before configuration/auth");
var start = new ProcessStartInfo("node") { UseShellExecute = false };
start.ArgumentList.Add("--test");
start.ArgumentList.Add(Path.Combine("tools", "test-extract-invoice.js"));
using var process = Process.Start(start) ?? throw new Exception("Could not start Node tool tests.");
await process.WaitForExitAsync();
Check(process.ExitCode == 0, "native extraction tool regression tests");
Console.WriteLine("PASS: twelve PDFs, accuracy/evidence/review gates, grounding, native tool calls, safe auth definition, retries and CLI.");

static JsonObject Extraction(string id)
{
    var expected = InvoiceDemo.Expected[id]!;
    var fields = new JsonObject();
    foreach (var name in new[] { "vendor", "invoice_id", "total" })
        fields[name] = new JsonObject
        {
            ["value"] = expected[name]?.DeepClone(), ["confidence"] = expected[name] is null ? 0d : 0.95,
            ["evidence"] = expected[name]?.ToString(), ["page"] = expected[name] is null ? null : JsonValue.Create(1)
        };
    return new JsonObject
    {
        ["source"] = InvoiceDemo.Source, ["document_id"] = id, ["model_id"] = "prebuilt-invoice",
        ["operation_id"] = "offline-evidence", ["status"] = "succeeded", ["page_count"] = 1,
        ["document_sha256"] = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine("samples", id + ".pdf")))),
        ["fields"] = fields, ["currency"] = expected["currency"]?.DeepClone(), ["needs_review"] = expected["total"] is null
    };
}
static JsonObject Answer(JsonObject extraction)
{
    var answer = new JsonObject();
    foreach (var name in new[] { "document_id", "currency", "needs_review", "operation_id" }) answer[name] = extraction[name]?.DeepClone();
    foreach (var name in new[] { "vendor", "invoice_id", "total" }) answer[name] = extraction["fields"]![name]!["value"]?.DeepClone();
    return answer;
}
static void Check(bool success, string label) { if (!success) throw new Exception(label); }
static void Reject(Action action, string label)
{
    try { action(); } catch (InvalidOperationException) { return; }
    throw new Exception("Accepted " + label);
}
