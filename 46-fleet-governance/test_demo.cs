#:property TargetFramework=net10.0
using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

if (!File.Exists(Path.Combine(Environment.CurrentDirectory, "demo.cs")))
    throw new DirectoryNotFoundException("Run this file from 46-fleet-governance.");
var wrapper = File.ReadAllText(Path.Combine("infra", "main.bicep"));
var resources = File.ReadAllText(Path.Combine("infra", "resources.bicep"));
var outputMappings = new Dictionary<string, string> {
    ["endpoint"] = "AZURE_OPENAI_ENDPOINT", ["deployment"] = "AZURE_OPENAI_DEPLOYMENT",
    ["projectEndpoint"] = "FOUNDRY_PROJECT_ENDPOINT", ["projectResourceId"] = "FOUNDRY_PROJECT_RESOURCE_ID",
    ["secondProjectEndpoint"] = "FOUNDRY_SECOND_PROJECT_ENDPOINT", ["secondProjectResourceId"] = "FOUNDRY_SECOND_PROJECT_RESOURCE_ID",
    ["applicationInsightsResourceId"] = "APPLICATION_INSIGHTS_RESOURCE_ID", ["workspaceId"] = "LOG_ANALYTICS_WORKSPACE_ID",
    ["policyAssignmentId"] = "FLEET_POLICY_ASSIGNMENT_ID", ["tenantId"] = "AZURE_TENANT_ID"
};
var resourceOutputs = Regex.Matches(resources, @"(?m)^output (\w+) string\b")
    .Select(match => match.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
if (!resourceOutputs.SetEquals(outputMappings.Keys)
    || outputMappings.Any(pair => !wrapper.Contains($"output {pair.Value} string = lab.outputs.{pair.Key}", StringComparison.Ordinal))
    || !wrapper.Contains("output AZURE_RESOURCE_GROUP string = group.name", StringComparison.Ordinal))
    throw new InvalidDataException("azd outputs must expose every resource output under the demo's environment variable names.");
var parameters = JsonNode.Parse(File.ReadAllText(Path.Combine("infra", "main.parameters.json")))!["parameters"]!;
foreach (var (name, value) in new Dictionary<string, string> {
    ["environmentName"] = "${AZURE_ENV_NAME}", ["location"] = "${AZURE_LOCATION}",
    ["principalId"] = "${AZURE_PRINCIPAL_ID}", ["accountName"] = "${AZURE_ACCOUNT_NAME=}",
    ["deploymentName"] = "${AZURE_DEPLOYMENT_NAME=gpt-5.4-mini}"
})
    if (parameters[name]?["value"]?.ToString() != value)
        throw new InvalidDataException($"azd parameter {name} has an unexpected value.");
Console.WriteLine("PASS: azd output and parameter mappings.");
var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
foreach (var value in new[] { "run", "--file", "demo.cs", "--", "--self-test" }) start.ArgumentList.Add(value);
using var process = Process.Start(start) ?? throw new InvalidOperationException("Unable to start the file-based app test harness.");
var stdout = process.StandardOutput.ReadToEnd();
var stderr = process.StandardError.ReadToEnd();
await process.WaitForExitAsync();
Console.Write(stdout);
Console.Error.Write(stderr);
if (process.ExitCode != 0) { Environment.ExitCode = process.ExitCode; return; }
var deploymentStart = new ProcessStartInfo("dotnet") { UseShellExecute = false };
foreach (var value in new[] { "run", "--file", "deploy_lab.cs", "--", "--self-test" }) deploymentStart.ArgumentList.Add(value);
deploymentStart.Environment["AZURE_OPENAI_ENDPOINT"] = "https://stale.example";
deploymentStart.Environment["FOUNDRY_PROJECT_RESOURCE_ID"] = "stale-project";
using var deployment = Process.Start(deploymentStart) ?? throw new InvalidOperationException("Unable to start deployment environment regression.");
await deployment.WaitForExitAsync();
if (deployment.ExitCode != 0) Environment.ExitCode = deployment.ExitCode;
