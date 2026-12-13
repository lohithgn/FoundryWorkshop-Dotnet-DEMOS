#!/usr/bin/env dotnet
#:property TargetFramework=net10.0
#:property JsonSerializerIsReflectionEnabledByDefault=true

using System.Text.Json;
using System.Text.RegularExpressions;

static string SourcePath([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;
var lab = Path.GetDirectoryName(SourcePath())!;
var wrapper = File.ReadAllText(Path.Combine(lab, "infra", "main.bicep"));
var resources = File.ReadAllText(Path.Combine(lab, "infra", "resources.bicep"));
var outputs = new Dictionary<string, string>
{
    ["AZURE_OPENAI_ENDPOINT"] = "endpoint",
    ["AZURE_OPENAI_DEPLOYMENT"] = "deployment",
    ["FOUNDRY_PROJECT_ENDPOINT"] = "projectEndpoint",
    ["FOUNDRY_PROJECT_RESOURCE_ID"] = "projectResourceId",
    ["APPLICATIONINSIGHTS_RESOURCE_ID"] = "applicationInsightsResourceId",
    ["AZURE_LOG_ANALYTICS_WORKSPACE_ID"] = "workspaceId"
};
var resourceOutputs = Regex.Matches(resources, @"(?m)^output (\w+) string =")
    .Select(match => match.Groups[1].Value).ToHashSet();
if (!resourceOutputs.SetEquals(outputs.Values)) throw new Exception("Resource outputs do not match azd output mappings.");
foreach (var (name, output) in outputs)
    if (!Regex.IsMatch(wrapper, $@"(?m)^output {name} string = lab\.outputs\.{output}\r?$"))
        throw new Exception($"Missing azd output mapping for {output}.");
if (!Regex.IsMatch(wrapper, @"(?m)^output AZURE_RESOURCE_GROUP string = group\.name\r?$"))
    throw new Exception("Missing resource group output.");

using var parameters = JsonDocument.Parse(File.ReadAllText(Path.Combine(lab, "infra", "main.parameters.json")));
var values = parameters.RootElement.GetProperty("parameters");
foreach (var (name, variable) in new Dictionary<string, string>
{
    ["environmentName"] = "AZURE_ENV_NAME",
    ["location"] = "AZURE_LOCATION",
    ["principalId"] = "AZURE_PRINCIPAL_ID"
})
    if (values.GetProperty(name).GetProperty("value").GetString() != "${" + variable + "}")
        throw new Exception($"Incorrect azd parameter mapping for {name}.");

var deployment = File.ReadAllText(Path.Combine(lab, "deploy_lab.cs"));
if (!deployment.Contains("""Path.Combine(lab, "infra", "resources.bicep")"""))
    throw new Exception("Standalone deployment must use the resource-group template.");
Console.WriteLine("PASS azd output, parameter, and standalone template mappings");
