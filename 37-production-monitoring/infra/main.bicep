targetScope = 'subscription'

param environmentName string
param location string
param principalId string

resource group 'Microsoft.Resources/resourceGroups@2025-04-01' = {
  name: 'rg-foundry-37-production-monitoring-${environmentName}'
  location: location
  tags: {
    SecurityControl: 'Ignore'
    SecurityExemption: 'StorageAccountKeyAccess'
    managedBy: 'foundry-lab-script'
    lab: '37-production-monitoring'
    'azd-env-name': environmentName
  }
}

module lab 'resources.bicep' = {
  name: 'lab'
  scope: group
  params: {
    location: location
    principalId: principalId
  }
}

output AZURE_RESOURCE_GROUP string = group.name
output AZURE_OPENAI_ENDPOINT string = lab.outputs.endpoint
output AZURE_OPENAI_DEPLOYMENT string = lab.outputs.deployment
output FOUNDRY_PROJECT_ENDPOINT string = lab.outputs.projectEndpoint
output FOUNDRY_PROJECT_RESOURCE_ID string = lab.outputs.projectResourceId
output APPLICATIONINSIGHTS_RESOURCE_ID string = lab.outputs.applicationInsightsResourceId
output AZURE_LOG_ANALYTICS_WORKSPACE_ID string = lab.outputs.workspaceId
