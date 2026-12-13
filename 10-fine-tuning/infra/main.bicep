targetScope = 'subscription'

param environmentName string
param location string
param principalId string
param deploymentName string = 'gpt-4.1-mini'
@minValue(1)
param capacity int = 10

resource group 'Microsoft.Resources/resourceGroups@2025-04-01' = {
  name: 'rg-foundry-10-fine-tuning-${environmentName}'
  location: location
  tags: {
    SecurityControl: 'Ignore'
    SecurityExemption: 'StorageAccountKeyAccess'
    managedBy: 'foundry-lab-script'
    lab: '10-fine-tuning'
    'azd-env-name': environmentName
  }
}

module lab 'resources.bicep' = {
  name: 'lab'
  scope: group
  params: {
    location: location
    principalId: principalId
    deploymentName: deploymentName
    capacity: capacity
  }
}

output AZURE_RESOURCE_GROUP string = group.name
output AZURE_OPENAI_ENDPOINT string = lab.outputs.endpoint
output AZURE_OPENAI_DEPLOYMENT string = lab.outputs.deployment
output AZURE_OPENAI_ACCOUNT_NAME string = lab.outputs.accountName
