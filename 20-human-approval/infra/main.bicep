targetScope = 'subscription'

param environmentName string
param location string
param principalId string
param deploymentName string = 'gpt-4.1-mini'

resource group 'Microsoft.Resources/resourceGroups@2025-04-01' = {
  name: 'rg-foundry-20-human-approval-${environmentName}'
  location: location
  tags: {
    SecurityControl: 'Ignore'
    SecurityExemption: 'StorageAccountKeyAccess'
    managedBy: 'foundry-lab-script'
    lab: '20-human-approval'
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
  }
}

output AZURE_RESOURCE_GROUP string = group.name
output AZURE_OPENAI_ENDPOINT string = lab.outputs.endpoint
output AZURE_OPENAI_DEPLOYMENT string = lab.outputs.deployment
