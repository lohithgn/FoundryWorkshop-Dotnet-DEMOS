#!/usr/bin/env dotnet
#:property TargetFramework=net10.0
#:property PublishAot=false

using System.Diagnostics;
using System.Text.Json;

var start = new ProcessStartInfo(OperatingSystem.IsWindows() ? "cmd.exe" : "az") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
if (OperatingSystem.IsWindows()) { start.ArgumentList.Add("/c"); start.ArgumentList.Add("az"); }
foreach (var arg in new[] { "bicep", "build", "--file", "infra/main.bicep", "--stdout" }) start.ArgumentList.Add(arg);
using var process = Process.Start(start) ?? throw new InvalidOperationException("Cannot start Azure CLI.");
var stdout = process.StandardOutput.ReadToEndAsync();
var stderr = process.StandardError.ReadToEndAsync();
await process.WaitForExitAsync();
if (process.ExitCode != 0) throw new InvalidOperationException(await stderr);
using var template = JsonDocument.Parse(await stdout);
var root = template.RootElement;
void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

Check(root.GetProperty("$schema").GetString()!.Contains("subscriptionDeploymentTemplate"), "Expected a subscription-scope template.");
var resources = root.GetProperty("resources").EnumerateArray().ToArray();
var group = resources.Single(item => item.GetProperty("type").GetString() == "Microsoft.Resources/resourceGroups");
Check(group.GetProperty("name").GetString()!.Contains("rg-foundry-gateway-token-limits-{0}"), "Unexpected resource group name.");
var tags = group.GetProperty("tags");
foreach (var (name, value) in new Dictionary<string, string>
{
    ["SecurityControl"] = "Ignore",
    ["SecurityExemption"] = "StorageAccountKeyAccess",
    ["managedBy"] = "foundry-lab-script",
    ["lab"] = "39-gateway-token-limits"
})
    Check(tags.GetProperty(name).GetString() == value, $"Unexpected {name} tag.");
Check(tags.GetProperty("azd-env-name").GetString()!.Contains("environmentName"), "Missing azd environment tag.");

var module = resources.Single(item => item.GetProperty("type").GetString() == "Microsoft.Resources/deployments");
var nested = module.GetProperty("properties").GetProperty("template");
var moduleParameters = module.GetProperty("properties").GetProperty("parameters");
foreach (var name in new[] { "location", "principalId", "publisherEmail" })
    Check(moduleParameters.GetProperty(name).GetProperty("value").GetString() == $"[parameters('{name}')]", $"Missing module parameter {name}.");
foreach (var name in new[] { "accountName", "gatewayName" })
    Check(nested.GetProperty("parameters").GetProperty(name).GetProperty("defaultValue").GetString()!.Contains("resourceGroup().id"), $"Missing resource-group default for {name}.");
var mappings = new Dictionary<string, string>
{
    ["AZURE_OPENAI_ENDPOINT"] = "endpoint",
    ["AZURE_OPENAI_DEPLOYMENT"] = "deployment",
    ["AI_GATEWAY_ENDPOINT"] = "gatewayEndpoint",
    ["FOUNDRY_PROJECT_RESOURCE_ID"] = "projectResourceId",
    ["SECOND_PROJECT_RESOURCE_ID"] = "secondProjectResourceId",
    ["GATEWAY_RESOURCE_ID"] = "gatewayResourceId"
};
var outputs = root.GetProperty("outputs");
Check(outputs.EnumerateObject().Count() == mappings.Count + 1, "Unexpected wrapper outputs.");
Check(outputs.TryGetProperty("AZURE_RESOURCE_GROUP", out _), "Missing resource group output.");
foreach (var (variable, name) in mappings)
{
    Check(nested.GetProperty("outputs").TryGetProperty(name, out _), $"Missing resource output {name}.");
    Check(outputs.GetProperty(variable).GetProperty("value").GetString()!.Contains($".outputs.{name}.value]"), $"Incorrect mapping for {variable}.");
}
Check(nested.GetProperty("outputs").EnumerateObject().Count() == mappings.Count, "Unmapped resource output.");
using var parameters = JsonDocument.Parse(File.ReadAllText("infra/main.parameters.json"));
var bindings = parameters.RootElement.GetProperty("parameters");
foreach (var (name, value) in new Dictionary<string, string>
{
    ["environmentName"] = "${AZURE_ENV_NAME}",
    ["location"] = "${AZURE_LOCATION}",
    ["principalId"] = "${AZURE_PRINCIPAL_ID}",
    ["publisherEmail"] = "${AZURE_PUBLISHER_EMAIL=workshop@example.com}"
})
    Check(bindings.GetProperty(name).GetProperty("value").GetString() == value, $"Incorrect parameter binding for {name}.");
Check(bindings.EnumerateObject().Count() == 4, "Unexpected parameter binding.");
Console.WriteLine("PASS: azd subscription template, tags, outputs and parameter bindings.");
