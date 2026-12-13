#:property TargetFramework=net10.0
using System.Diagnostics;
using System.Text.Json;

if (!File.Exists("azure.yaml"))
    throw new DirectoryNotFoundException("Run this file from 42-managed-harness-tool-search.");

var start = new ProcessStartInfo(OperatingSystem.IsWindows() ? "cmd.exe" : "az") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
if (OperatingSystem.IsWindows()) { start.ArgumentList.Add("/c"); start.ArgumentList.Add("az"); }
foreach (var value in new[] { "bicep", "build", "--file", "infra/main.bicep", "--stdout" }) start.ArgumentList.Add(value);
using var process = Process.Start(start) ?? throw new InvalidOperationException("Unable to start Bicep.");
var stdout = process.StandardOutput.ReadToEnd();
var stderr = process.StandardError.ReadToEnd();
await process.WaitForExitAsync();
if (process.ExitCode != 0) throw new InvalidOperationException(stderr);

using var template = JsonDocument.Parse(stdout);
using var parameterFile = JsonDocument.Parse(File.ReadAllText("infra/main.parameters.json"));
var root = template.RootElement;
var parameters = root.GetProperty("parameters");
var values = parameterFile.RootElement.GetProperty("parameters");
foreach (var (name, value) in new Dictionary<string, string> {
    ["environmentName"] = "${AZURE_ENV_NAME}", ["location"] = "${AZURE_LOCATION}",
    ["principalId"] = "${AZURE_PRINCIPAL_ID}", ["accountName"] = "${AZURE_ACCOUNT_NAME=}",
    ["projectName"] = "${AZURE_PROJECT_NAME=managed-harness-tool-search}",
    ["deploymentName"] = "${AZURE_DEPLOYMENT_NAME=gpt-5.4-mini}", ["capacity"] = "${AZURE_CAPACITY=10}"
})
{
    if (!parameters.TryGetProperty(name, out _) || values.GetProperty(name).GetProperty("value").GetString() != value)
        throw new InvalidOperationException($"Missing or incorrect azd parameter: {name}");
}
if (parameters.GetProperty("location").GetProperty("defaultValue").GetString() != "swedencentral" ||
    parameters.GetProperty("capacity").GetProperty("defaultValue").GetInt32() != 10)
    throw new InvalidOperationException("Incorrect lab defaults.");

var resources = root.GetProperty("resources").EnumerateArray().ToArray();
var group = resources.Single(r => r.GetProperty("type").GetString() == "Microsoft.Resources/resourceGroups");
var tags = group.GetProperty("tags");
if (tags.GetProperty("SecurityControl").GetString() != "Ignore" ||
    tags.GetProperty("SecurityExemption").GetString() != "StorageAccountKeyAccess")
    throw new InvalidOperationException("Missing resource group security tags.");
var module = resources.Single(r => r.GetProperty("type").GetString() == "Microsoft.Resources/deployments");
var nested = module.GetProperty("properties").GetProperty("template");
foreach (var (output, nestedOutput) in new Dictionary<string, string> {
    ["AZURE_OPENAI_ENDPOINT"] = "endpoint", ["AZURE_OPENAI_DEPLOYMENT"] = "deployment",
    ["FOUNDRY_PROJECT_ENDPOINT"] = "projectEndpoint", ["FOUNDRY_PROJECT_RESOURCE_ID"] = "projectResourceId"
})
{
    if (!nested.GetProperty("outputs").TryGetProperty(nestedOutput, out _) ||
        !root.GetProperty("outputs").GetProperty(output).GetProperty("value").GetString()!.Contains($".outputs.{nestedOutput}.value"))
        throw new InvalidOperationException($"Incorrect azd output: {output}");
}
if (!root.GetProperty("outputs").TryGetProperty("AZURE_RESOURCE_GROUP", out _))
    throw new InvalidOperationException("Missing resource group output.");

var hooks = File.ReadAllLines("azure.yaml").Where(line => line.TrimStart().StartsWith("run: ")).ToArray();
if (hooks.Length != 2 || hooks.Any(line =>
    !line.Contains("../tools/azd-hooks.cs -- postprovision") ||
    line.IndexOf("-- postprovision", StringComparison.Ordinal) >= line.IndexOf("-- --preflight", StringComparison.Ordinal)))
    throw new InvalidOperationException("Postprovision must save outputs before running preflight on both platforms.");
Console.WriteLine("PASS: azd parameters, outputs, security tags and postprovision hooks.");
