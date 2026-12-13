targetScope = 'subscription'

param environmentName string
param location string
param principalId string
param accountName string = ''
param deploymentName string = 'model-router'
param modelVersion string = '2025-11-18'
param capacity int = 10

resource group 'Microsoft.Resources/resourceGroups@2025-04-01' = {
  name: 'rg-foundry-1-model-router-${environmentName}'
  location: location
  tags: {
    SecurityControl: 'Ignore'
    SecurityExemption: 'StorageAccountKeyAccess'
    managedBy: 'foundry-lab-script'
    lab: '1-model-router'
    'azd-env-name': environmentName
  }
}

module lab 'resources.bicep' = {
  name: 'lab'
  scope: group
  params: {
    location: location
    principalId: principalId
    accountName: empty(accountName) ? 'foundry-router-${uniqueString(group.id)}' : accountName
    deploymentName: deploymentName
    modelVersion: modelVersion
    capacity: capacity
  }
}

output AZURE_RESOURCE_GROUP string = group.name
output AZURE_OPENAI_ENDPOINT string = lab.outputs.endpoint
output AZURE_OPENAI_DEPLOYMENT string = lab.outputs.deployment
output AZURE_OPENAI_ACCOUNT_RESOURCE_ID string = lab.outputs.accountResourceId
