targetScope = 'subscription'

param environmentName string
param location string
param principalId string
@description('Search region; can differ from the model region when Search has capacity constraints.')
param searchLocation string = location

resource group 'Microsoft.Resources/resourceGroups@2025-04-01' = {
  name: 'rg-foundry-rag-fundamentals-${environmentName}'
  location: location
  tags: {
    SecurityControl: 'Ignore'
    SecurityExemption: 'StorageAccountKeyAccess'
    managedBy: 'foundry-lab-script'
    lab: '17-rag-fundamentals'
    'azd-env-name': environmentName
  }
}

module lab 'resources.bicep' = {
  name: 'lab'
  scope: group
  params: {
    location: location
    principalId: principalId
    searchLocation: searchLocation
  }
}

output AZURE_RESOURCE_GROUP string = group.name
output AZURE_OPENAI_ENDPOINT string = lab.outputs.endpoint
output AZURE_OPENAI_DEPLOYMENT string = lab.outputs.deployment
output AZURE_OPENAI_EMBEDDING_DEPLOYMENT string = lab.outputs.embeddingDeployment
output AZURE_SEARCH_ENDPOINT string = lab.outputs.searchEndpoint
