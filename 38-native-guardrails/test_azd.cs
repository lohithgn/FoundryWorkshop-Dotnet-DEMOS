#!/usr/bin/env dotnet
#:property TargetFramework=net10.0
#:property PublishAot=false

using System.Diagnostics;
using System.Text.Json;

var start = new ProcessStartInfo(OperatingSystem.IsWindows() ? "cmd.exe" : "az") { RedirectStandardOutput = true, UseShellExecute = false };
if (OperatingSystem.IsWindows()) { start.ArgumentList.Add("/c"); start.ArgumentList.Add("az"); }
foreach (var arg in new[] { "bicep", "build", "--file", "infra/main.bicep", "--stdout" })
    start.ArgumentList.Add(arg);
using var process = Process.Start(start) ?? throw new InvalidOperationException("Cannot start az.");
var compiled = await process.StandardOutput.ReadToEndAsync();
await process.WaitForExitAsync();
if (process.ExitCode != 0) throw new InvalidOperationException("Bicep build failed.");
using var document = JsonDocument.Parse(compiled);
var template = document.RootElement;

void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

Assert(template.GetProperty("$schema").GetString()!.Contains("subscriptionDeploymentTemplate"), "Expected subscription scope.");
var resources = template.GetProperty("resources").EnumerateArray().ToArray();
var group = resources.Single(r => r.GetProperty("type").GetString() == "Microsoft.Resources/resourceGroups");
var tags = group.GetProperty("tags");
foreach (var (name, value) in new Dictionary<string, string>
{
    ["SecurityControl"] = "Ignore",
    ["SecurityExemption"] = "StorageAccountKeyAccess",
    ["managedBy"] = "foundry-lab-script",
    ["lab"] = "38-native-guardrails"
})
    Assert(tags.GetProperty(name).GetString() == value, $"Incorrect {name} tag.");
Assert(tags.GetProperty("azd-env-name").GetString()!.Contains("environmentName"), "Missing azd environment tag.");
Assert(group.GetProperty("name").GetString()!.Contains("rg-foundry-native-guardrails-"), "Incorrect group name.");

var module = resources.Single(r => r.GetProperty("type").GetString() == "Microsoft.Resources/deployments");
var moduleParams = module.GetProperty("properties").GetProperty("parameters");
foreach (var name in new[] { "location", "principalId" })
    Assert(moduleParams.GetProperty(name).GetProperty("value").GetString()!.Contains($"parameters('{name}')"), $"Missing {name} pass-through.");
var accountName = moduleParams.GetProperty("accountName").GetString()!;
Assert(accountName.Contains("uniqueString") && accountName.Contains("parameters('accountName')"), "Account default or override missing.");

var mapping = new Dictionary<string, string>
{
    ["AZURE_OPENAI_ENDPOINT"] = "endpoint",
    ["AZURE_OPENAI_DEPLOYMENT"] = "deployment",
    ["ACCOUNT_RESOURCE_ID"] = "accountResourceId",
    ["GUARDRAIL_POLICY_NAME"] = "guardrailPolicyName",
    ["BLOCKLIST_NAME"] = "blocklistName",
    ["FOUNDRY_PROJECT_ENDPOINT"] = "projectEndpoint",
    ["AGENT_DEPLOYMENT"] = "agentDeployment"
};
var outputs = template.GetProperty("outputs");
Assert(outputs.EnumerateObject().Count() == mapping.Count + 1, "Unexpected wrapper outputs.");
Assert(outputs.TryGetProperty("AZURE_RESOURCE_GROUP", out _), "Missing resource group output.");
foreach (var (name, output) in mapping)
    Assert(outputs.GetProperty(name).GetProperty("value").GetString()!.Contains($".outputs.{output}.value"), $"Incorrect {name} mapping.");

using var parameters = JsonDocument.Parse(await File.ReadAllTextAsync("infra/main.parameters.json"));
var values = parameters.RootElement.GetProperty("parameters");
foreach (var (name, value) in new Dictionary<string, string>
{
    ["environmentName"] = "${AZURE_ENV_NAME}",
    ["location"] = "${AZURE_LOCATION}",
    ["principalId"] = "${AZURE_PRINCIPAL_ID}",
    ["accountName"] = "${AZURE_ACCOUNT_NAME=}"
})
    Assert(values.GetProperty(name).GetProperty("value").GetString() == value, $"Incorrect {name} parameter.");
Assert(values.EnumerateObject().Count() == 4, "Unexpected parameters.");
var yaml = await File.ReadAllTextAsync("azure.yaml");
Assert(yaml.Contains("postprovision:") && yaml.Split("../tools/azd-hooks.cs -- postprovision").Length == 3, "Missing postprovision hooks.");
Assert((await File.ReadAllTextAsync("deploy_lab.cs")).Contains("\"infra\", \"resources.bicep\""), "Standalone deployment must use resource-group template.");
Console.WriteLine("PASS azd wrapper, parameters, outputs, hooks, and standalone template (offline).");
