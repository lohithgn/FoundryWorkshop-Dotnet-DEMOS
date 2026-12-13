targetScope = 'subscription'

param environmentName string
param location string
param principalId string
param searchLocation string = 'westus2'

resource group 'Microsoft.Resources/resourceGroups@2025-04-01' = {
  name: 'rg-foundry-45-governed-iq-${environmentName}'
  location: location
  tags: {
    SecurityControl: 'Ignore'
    SecurityExemption: 'StorageAccountKeyAccess'
    managedBy: 'foundry-lab-script'
    lab: '45-governed-iq'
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
output FOUNDRY_PROJECT_ENDPOINT string = lab.outputs.projectEndpoint
output AZURE_OPENAI_DEPLOYMENT string = lab.outputs.deployment
output FOUNDRY_PROJECT_RESOURCE_ID string = lab.outputs.projectResourceId
output AZURE_OPENAI_EMBEDDING_DEPLOYMENT string = lab.outputs.embeddingDeployment
output AZURE_STORAGE_BLOB_ENDPOINT string = lab.outputs.storageEndpoint
output AZURE_STORAGE_RESOURCE_ID string = lab.outputs.storageResourceId
output GOVERNED_IQ_CONTAINER_RESOURCE_ID string = lab.outputs.containerResourceId
output AZURE_SEARCH_ENDPOINT string = lab.outputs.searchEndpoint
output AZURE_SEARCH_RESOURCE_ID string = lab.outputs.searchResourceId
output AZURE_TENANT_ID string = lab.outputs.tenantId
output AZURE_PRINCIPAL_ID string = lab.outputs.principalId
