#:property TargetFramework=net10.0
using System.Text.Json;

var lab = Environment.CurrentDirectory;
var main = await File.ReadAllTextAsync(Path.Combine(lab, "infra", "main.bicep"));
var yaml = await File.ReadAllTextAsync(Path.Combine(lab, "azure.yaml"));
using var parameters = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(lab, "infra", "main.parameters.json")));

var outputs = new Dictionary<string, string>
{
    ["AZURE_RESOURCE_GROUP"] = "group.name",
    ["AZURE_OPENAI_ENDPOINT"] = "lab.outputs.endpoint",
    ["FOUNDRY_PROJECT_ENDPOINT"] = "lab.outputs.projectEndpoint",
    ["AZURE_OPENAI_DEPLOYMENT"] = "lab.outputs.deployment",
    ["FOUNDRY_PROJECT_RESOURCE_ID"] = "lab.outputs.projectResourceId",
    ["AZURE_OPENAI_EMBEDDING_DEPLOYMENT"] = "lab.outputs.embeddingDeployment",
    ["AZURE_STORAGE_BLOB_ENDPOINT"] = "lab.outputs.storageEndpoint",
    ["AZURE_STORAGE_RESOURCE_ID"] = "lab.outputs.storageResourceId",
    ["GOVERNED_IQ_CONTAINER_RESOURCE_ID"] = "lab.outputs.containerResourceId",
    ["AZURE_SEARCH_ENDPOINT"] = "lab.outputs.searchEndpoint",
    ["AZURE_SEARCH_RESOURCE_ID"] = "lab.outputs.searchResourceId",
    ["AZURE_TENANT_ID"] = "lab.outputs.tenantId",
    ["AZURE_PRINCIPAL_ID"] = "lab.outputs.principalId",
};

Require(main.Contains("targetScope = 'subscription'", StringComparison.Ordinal), "main.bicep must be subscription scoped.");
Require(main.Contains("rg-foundry-45-governed-iq-${environmentName}", StringComparison.Ordinal), "resource group name must include the lab and environment.");
Require(main.Contains("module lab 'resources.bicep'", StringComparison.Ordinal), "main.bicep must call resources.bicep.");
Require(main.Contains("param location string\n", StringComparison.Ordinal), "location must be required.");
Require(main.Contains("param searchLocation string = 'westus2'", StringComparison.Ordinal), "searchLocation must default to westus2.");
foreach (var (name, value) in outputs)
    Require(main.Contains($"output {name} string = {value}", StringComparison.Ordinal), $"missing output mapping for {name}.");

var parameterValues = parameters.RootElement.GetProperty("parameters");
Require(parameterValues.GetProperty("location").GetProperty("value").GetString() == "${AZURE_LOCATION}", "location parameter mapping is incorrect.");
Require(parameterValues.GetProperty("searchLocation").GetProperty("value").GetString() == "${AZURE_SEARCH_LOCATION=westus2}", "searchLocation parameter mapping is incorrect.");
Require(yaml.Contains("provider: bicep", StringComparison.Ordinal), "azure.yaml must use the Bicep provider.");
Require(yaml.Contains("../tools/azd-hooks.cs -- postprovision", StringComparison.Ordinal), "azure.yaml must configure the postprovision hook.");
Require(!Directory.Exists(Path.Combine(lab, "infra", "azd")), "infra/azd must not exist.");
Console.WriteLine("PASS: azd wrapper, parameters, hook, and demo output mappings.");

static void Require(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}
