targetScope = 'subscription'

param environmentName string
param location string
param principalId string
param searchLocation string = location

resource group 'Microsoft.Resources/resourceGroups@2025-04-01' = {
  name: 'rg-foundry-permission-aware-retrieval-${environmentName}'
  location: location
  tags: {
    SecurityControl: 'Ignore'
    SecurityExemption: 'StorageAccountKeyAccess'
    managedBy: 'foundry-lab-script'
    lab: '21-permission-aware-retrieval'
    'azd-env-name': environmentName
  }
}

module lab 'resources.bicep' = {
  name: 'lab'
  scope: group
  params: {
    location: location
    principalId: principalId
    searchLocation: empty(searchLocation) ? location : searchLocation
  }
}

output AZURE_RESOURCE_GROUP string = group.name
output AZURE_OPENAI_ENDPOINT string = lab.outputs.endpoint
output AZURE_OPENAI_DEPLOYMENT string = lab.outputs.deployment
output AZURE_SEARCH_ENDPOINT string = lab.outputs.searchEndpoint
