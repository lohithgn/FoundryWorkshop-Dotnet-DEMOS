targetScope = 'subscription'

param environmentName string
param location string
param principalId string
@allowed(['User', 'ServicePrincipal', 'Group'])
param principalType string = 'User'
@minValue(1)
param capacity int = 10
param routerVersion string = '2025-11-18'

resource group 'Microsoft.Resources/resourceGroups@2025-04-01' = {
  name: 'rg-foundry-model-benchmark-${environmentName}'
  location: location
  tags: {
    SecurityControl: 'Ignore'
    SecurityExemption: 'StorageAccountKeyAccess'
    managedBy: 'foundry-lab-script'
    lab: '15-model-benchmark'
    'azd-env-name': environmentName
  }
}

module lab 'resources.bicep' = {
  name: 'lab'
  scope: group
  params: {
    location: location
    principalId: principalId
    principalType: principalType
    capacity: capacity
    routerVersion: routerVersion
  }
}

output AZURE_RESOURCE_GROUP string = group.name
output AZURE_OPENAI_ENDPOINT string = lab.outputs.endpoint
output AZURE_OPENAI_DEPLOYMENT string = lab.outputs.deployment
output AZURE_OPENAI_ALTERNATE_DEPLOYMENT string = lab.outputs.alternateDeployment
output AZURE_OPENAI_ROUTER_DEPLOYMENT string = lab.outputs.routerDeployment
