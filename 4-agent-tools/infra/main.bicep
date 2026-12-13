targetScope = 'subscription'

param environmentName string
param location string
param principalId string
param functionLocation string = 'westus2'

resource group 'Microsoft.Resources/resourceGroups@2025-04-01' = {
  name: 'rg-foundry-agent-tools-${environmentName}'
  location: location
  tags: {
    SecurityControl: 'Ignore'
    SecurityExemption: 'StorageAccountKeyAccess'
    managedBy: 'foundry-lab-script'
    lab: '4-agent-tools'
    'azd-env-name': environmentName
  }
}

module lab 'resources.bicep' = {
  name: 'lab'
  scope: group
  params: {
    location: location
    principalId: principalId
    functionLocation: functionLocation
  }
}

output AZURE_RESOURCE_GROUP string = group.name
output AZURE_OPENAI_ENDPOINT string = lab.outputs.endpoint
output AZURE_OPENAI_DEPLOYMENT string = lab.outputs.deployment
output FOUNDRY_PROJECT_ENDPOINT string = lab.outputs.projectEndpoint
output WORKSHOP_TOOL_ENDPOINT string = lab.outputs.toolEndpoint
