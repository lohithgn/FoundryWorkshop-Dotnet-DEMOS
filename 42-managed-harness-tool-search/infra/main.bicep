targetScope = 'subscription'

param environmentName string
@allowed([
  'australiaeast'
  'canadacentral'
  'centralus'
  'germanywestcentral'
  'japaneast'
  'swedencentral'
  'uksouth'
  'westeurope'
  'westus'
])
param location string = 'swedencentral'
param principalId string
param accountName string = ''
param projectName string = 'managed-harness-tool-search'
param deploymentName string = 'gpt-5.4-mini'
@minValue(1)
@maxValue(10)
param capacity int = 10

resource group 'Microsoft.Resources/resourceGroups@2025-04-01' = {
  name: 'rg-foundry-managed-harness-tool-search-${environmentName}'
  location: location
  tags: {
    SecurityControl: 'Ignore'
    SecurityExemption: 'StorageAccountKeyAccess'
    managedBy: 'foundry-lab-script'
    lab: '42-managed-harness-tool-search'
    'azd-env-name': environmentName
  }
}

module lab 'resources.bicep' = {
  name: 'lab'
  scope: group
  params: {
    location: location
    principalId: principalId
    accountName: empty(accountName) ? 'foundry-harness-${uniqueString(group.id)}' : accountName
    projectName: projectName
    deploymentName: deploymentName
    capacity: capacity
  }
}

output AZURE_RESOURCE_GROUP string = group.name
output AZURE_OPENAI_ENDPOINT string = lab.outputs.endpoint
output AZURE_OPENAI_DEPLOYMENT string = lab.outputs.deployment
output FOUNDRY_PROJECT_ENDPOINT string = lab.outputs.projectEndpoint
output FOUNDRY_PROJECT_RESOURCE_ID string = lab.outputs.projectResourceId
