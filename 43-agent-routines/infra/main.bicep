targetScope = 'subscription'

param environmentName string
param location string
param principalId string

var securityTags = {
  SecurityControl: 'Ignore'
  SecurityExemption: 'StorageAccountKeyAccess'
}

resource group 'Microsoft.Resources/resourceGroups@2025-04-01' = {
  name: 'rg-foundry-agent-routines-${environmentName}'
  location: location
  tags: union(securityTags, {
    managedBy: 'foundry-lab-script'
    lab: '43-agent-routines'
    'azd-env-name': environmentName
  })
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
