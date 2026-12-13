targetScope = 'subscription'

param environmentName string
param location string
param principalId string
param projectName string = 'browser-runbook'
param deploymentName string = 'gpt-4.1-mini'
param modelName string = 'gpt-4.1-mini'
param modelVersion string = '2025-04-14'
@minValue(1)
param capacity int = 10
param functionLocation string = location

resource group 'Microsoft.Resources/resourceGroups@2025-04-01' = {
  name: 'rg-foundry-32-browser-runbook-${environmentName}'
  location: location
  tags: {
    SecurityControl: 'Ignore'
    SecurityExemption: 'StorageAccountKeyAccess'
    managedBy: 'foundry-lab-script'
    lab: '32-browser-runbook'
    'azd-env-name': environmentName
  }
}

module lab 'resources.bicep' = {
  name: 'lab'
  scope: group
  params: {
    location: location
    principalId: principalId
    projectName: projectName
    deploymentName: deploymentName
    modelName: modelName
    modelVersion: modelVersion
    capacity: capacity
    functionLocation: functionLocation
  }
}

output AZURE_RESOURCE_GROUP string = group.name
output AZURE_OPENAI_ENDPOINT string = lab.outputs.endpoint
output AZURE_OPENAI_DEPLOYMENT string = lab.outputs.deployment
output FOUNDRY_PROJECT_ENDPOINT string = lab.outputs.projectEndpoint
output WORKSHOP_TOOL_ENDPOINT string = lab.outputs.toolEndpoint
output FOUNDRY_PROJECT_RESOURCE_ID string = lab.outputs.projectResourceId
output PLAYWRIGHT_WORKSPACE_RESOURCE_ID string = lab.outputs.playwrightWorkspaceResourceId
output PLAYWRIGHT_MCP_ENDPOINT string = lab.outputs.playwrightMcpEndpoint
output BROWSER_CONNECTION_PREREQUISITE string = lab.outputs.browserConnectionPrerequisite
