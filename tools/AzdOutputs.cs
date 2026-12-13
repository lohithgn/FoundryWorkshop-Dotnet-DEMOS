internal static class AzdOutputs
{
    internal static readonly Dictionary<string, string> Variables = new(StringComparer.Ordinal)
    {
        ["endpoint"] = "AZURE_OPENAI_ENDPOINT",
        ["deployment"] = "AZURE_OPENAI_DEPLOYMENT",
        ["reasoningDeployment"] = "AZURE_OPENAI_REASONING_DEPLOYMENT",
        ["batchDeployment"] = "AZURE_OPENAI_BATCH_DEPLOYMENT",
        ["embeddingDeployment"] = "AZURE_OPENAI_EMBEDDING_DEPLOYMENT",
        ["projectEndpoint"] = "FOUNDRY_PROJECT_ENDPOINT",
        ["toolEndpoint"] = "WORKSHOP_TOOL_ENDPOINT",
        ["searchEndpoint"] = "AZURE_SEARCH_ENDPOINT",
        ["agentIdentityId"] = "ENTRA_AGENT_ID",
        ["contentSafetyEndpoint"] = "CONTENT_SAFETY_ENDPOINT",
        ["deniedEndpoint"] = "WORKSHOP_DENIED_ENDPOINT",
        ["alternateDeployment"] = "AZURE_OPENAI_ALTERNATE_DEPLOYMENT",
        ["routerDeployment"] = "AZURE_OPENAI_ROUTER_DEPLOYMENT",
        ["applicationInsightsConnectionString"] = "APPLICATIONINSIGHTS_CONNECTION_STRING",
        ["projectResourceId"] = "FOUNDRY_PROJECT_RESOURCE_ID",
        ["tenantId"] = "AZURE_TENANT_ID",
        ["searchResourceId"] = "AZURE_SEARCH_RESOURCE_ID",
        ["storageEndpoint"] = "AZURE_STORAGE_BLOB_ENDPOINT",
        ["storageResourceId"] = "AZURE_STORAGE_RESOURCE_ID",
    };

    internal static string Variable(string name) => Variables.GetValueOrDefault(name,
        System.Text.RegularExpressions.Regex.Replace(name, "([a-z0-9])([A-Z])", "$1_$2").ToUpperInvariant());
}
