targetScope = 'subscription'

param environmentName string
param location string
param principalId string

resource group 'Microsoft.Resources/resourceGroups@2025-04-01' = {
  name: 'rg-foundry-model-basics-${environmentName}'
  location: location
  tags: {
    SecurityControl: 'Ignore'
    SecurityExemption: 'StorageAccountKeyAccess'
    managedBy: 'foundry-lab-script'
    lab: '0-model-basics'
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
output AZURE_OPENAI_REASONING_DEPLOYMENT string = lab.outputs.reasoningDeployment
output AZURE_OPENAI_BATCH_DEPLOYMENT string = lab.outputs.batchDeployment
