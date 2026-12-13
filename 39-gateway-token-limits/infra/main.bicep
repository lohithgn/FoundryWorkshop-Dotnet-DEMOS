targetScope = 'subscription'

param environmentName string
param location string
param principalId string
param publisherEmail string = 'workshop@example.com'

resource group 'Microsoft.Resources/resourceGroups@2025-04-01' = {
  name: 'rg-foundry-39-gateway-token-limits-${environmentName}'
  location: location
  tags: {
    SecurityControl: 'Ignore'
    SecurityExemption: 'StorageAccountKeyAccess'
    managedBy: 'foundry-lab-script'
    lab: '39-gateway-token-limits'
    'azd-env-name': environmentName
  }
}

module lab 'resources.bicep' = {
  name: 'lab'
  scope: group
  params: {
    location: location
    principalId: principalId
    publisherEmail: publisherEmail
  }
}

output AZURE_RESOURCE_GROUP string = group.name
output AZURE_OPENAI_ENDPOINT string = lab.outputs.endpoint
output AZURE_OPENAI_DEPLOYMENT string = lab.outputs.deployment
output AI_GATEWAY_ENDPOINT string = lab.outputs.gatewayEndpoint
output FOUNDRY_PROJECT_RESOURCE_ID string = lab.outputs.projectResourceId
output SECOND_PROJECT_RESOURCE_ID string = lab.outputs.secondProjectResourceId
output GATEWAY_RESOURCE_ID string = lab.outputs.gatewayResourceId
