#:property TargetFramework=net10.0
using System.Diagnostics;
using System.Text.Json.Nodes;

if (!File.Exists(Path.Combine(Environment.CurrentDirectory, "demo.cs")))
    throw new DirectoryNotFoundException("Run this file from 44-evaluation-optimizer.");
var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
foreach (var value in new[] { "run", "--file", "demo.cs", "--", "--self-test" }) start.ArgumentList.Add(value);
using var process = Process.Start(start) ?? throw new InvalidOperationException("Unable to start the file-based app test harness.");
var stdout = process.StandardOutput.ReadToEnd();
var stderr = process.StandardError.ReadToEnd();
await process.WaitForExitAsync();
Console.Write(stdout);
Console.Error.Write(stderr);
if (process.ExitCode != 0) { Environment.ExitCode = process.ExitCode; return; }

var temporary = Directory.CreateTempSubdirectory("optimizer-offline-");
try
{
    File.Copy("demo.cs", Path.Combine(temporary.FullName, "demo.cs"));
    Directory.CreateDirectory(Path.Combine(temporary.FullName, "infra"));
    File.Copy(Path.Combine("infra", "main.bicep"), Path.Combine(temporary.FullName, "infra", "main.bicep"));
    var state = Directory.CreateDirectory(Path.Combine(temporary.FullName, ".azure")).FullName;
    await File.WriteAllTextAsync(Path.Combine(state, "live-report.json"),
        """{"status":"PASS","dataset_status":"PASS","evaluator_status":"PASS","optimizer_status":"PASS","blockers":[]}""");
    var failureStart = new ProcessStartInfo("dotnet") { WorkingDirectory = temporary.FullName, UseShellExecute = false,
        RedirectStandardOutput = true, RedirectStandardError = true };
    foreach (var value in new[] { "run", "--file", "demo.cs", "--", "--stage", "holdout" }) failureStart.ArgumentList.Add(value);
    foreach (var name in new[] { "AZURE_OPENAI_ENDPOINT", "FOUNDRY_PROJECT_ENDPOINT", "AZURE_OPENAI_DEPLOYMENT", "FOUNDRY_OPTIMIZATION_DEPLOYMENT" })
        failureStart.Environment.Remove(name);
    using var failure = Process.Start(failureStart) ?? throw new InvalidOperationException("Unable to start persistence regression.");
    var failureOutput = failure.StandardOutput.ReadToEndAsync();
    var failureError = failure.StandardError.ReadToEndAsync();
    await failure.WaitForExitAsync();
    var output = await failureOutput + await failureError;
    var saved = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(state, "live-report.json")))!;
    if (failure.ExitCode != 1 || saved["status"]?.ToString() != "BLOCKED"
        || saved["blockers"]?.AsArray().Single()?["feature"]?.ToString() != "preflight"
        || !output.Contains("missing endpoint", StringComparison.Ordinal))
        throw new InvalidDataException("A failed stage-only preflight must replace stale PASS evidence and exit nonzero: " + output);
    Console.WriteLine("PASS: stage-only preflight failure persists BLOCKED over an earlier PASS and exits 1.");
}
finally { temporary.Delete(recursive: true); }

var bicepStart = new ProcessStartInfo(OperatingSystem.IsWindows() ? "cmd.exe" : "az") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
if (OperatingSystem.IsWindows()) { bicepStart.ArgumentList.Add("/c"); bicepStart.ArgumentList.Add("az"); }
foreach (var value in new[] { "bicep", "build", "--file", "infra/main.bicep", "--stdout" }) bicepStart.ArgumentList.Add(value);
using var bicep = Process.Start(bicepStart) ?? throw new InvalidOperationException("Unable to build azd infrastructure.");
var templateOutput = bicep.StandardOutput.ReadToEndAsync();
var templateError = bicep.StandardError.ReadToEndAsync();
await bicep.WaitForExitAsync();
if (bicep.ExitCode != 0) throw new InvalidDataException("Unable to build azd infrastructure: " + await templateError);
var template = JsonNode.Parse(await templateOutput)!;
var outputMappings = new Dictionary<string, string> {
    ["AZURE_OPENAI_ENDPOINT"] = "endpoint", ["AZURE_OPENAI_DEPLOYMENT"] = "deployment",
    ["FOUNDRY_PROJECT_ENDPOINT"] = "projectEndpoint", ["FOUNDRY_PROJECT_RESOURCE_ID"] = "projectResourceId",
    ["FOUNDRY_OPTIMIZATION_DEPLOYMENT"] = "optimizationDeployment"
};
var templateOutputs = template["outputs"]!.AsObject();
if (templateOutputs.Count != outputMappings.Count + 1 || templateOutputs["AZURE_RESOURCE_GROUP"] is null)
    throw new InvalidDataException("The azd wrapper must expose the resource group and every lab output.");
foreach (var (environment, outputName) in outputMappings)
    if (templateOutputs[environment]?["value"]?.ToString().Contains($".outputs.{outputName}.value", StringComparison.Ordinal) != true)
        throw new InvalidDataException($"The azd output {environment} must map to {outputName}.");
var resources = template["resources"]!.AsArray();
var group = resources.Single(resource => resource?["type"]?.ToString() == "Microsoft.Resources/resourceGroups")!;
if (!group["name"]!.ToString().Contains("rg-foundry-evaluation-optimizer-", StringComparison.Ordinal)
    || group["tags"]?["SecurityControl"]?.ToString() != "Ignore"
    || group["tags"]?["SecurityExemption"]?.ToString() != "StorageAccountKeyAccess")
    throw new InvalidDataException("The azd resource group must retain the lab name and required security tags.");
var module = resources.Single(resource => resource?["type"]?.ToString() == "Microsoft.Resources/deployments")!;
var moduleParameters = module["properties"]!["parameters"]!;
if (!moduleParameters["accountName"]!.ToString().Contains("uniqueString", StringComparison.Ordinal)
    || moduleParameters["capacity"]?["value"]?.ToString().Contains("int(parameters('capacity'))", StringComparison.Ordinal) != true)
    throw new InvalidDataException("The azd wrapper must preserve the generated account name and numeric capacity.");
var parameters = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine("infra", "main.parameters.json")))!["parameters"]!.AsObject();
if (!parameters.Select(pair => pair.Key).Order().SequenceEqual(template["parameters"]!.AsObject().Select(pair => pair.Key).Order()))
    throw new InvalidDataException("The azd parameter file must supply every wrapper parameter.");
Console.WriteLine("PASS: azd wrapper exposes the lab outputs, security tags, and deployment parameters.");
