targetScope = 'subscription'

param environmentName string
param location string
param principalId string
param projectName string = 'agent-skills'
param deploymentName string = 'gpt-4.1-mini'
@minValue(1)
param capacity int = 10

resource group 'Microsoft.Resources/resourceGroups@2025-04-01' = {
  name: 'rg-foundry-28-agent-skills-${environmentName}'
  location: location
  tags: {
    SecurityControl: 'Ignore'
    SecurityExemption: 'StorageAccountKeyAccess'
    managedBy: 'foundry-lab-script'
    lab: '28-agent-skills'
    'azd-env-name': environmentName
  }
}

var accountName = 'foundry-skills-${uniqueString(group.id)}'

module lab 'resources.bicep' = {
  name: 'lab'
  scope: group
  params: {
    location: location
    principalId: principalId
    accountName: accountName
    projectName: projectName
    deploymentName: deploymentName
    capacity: capacity
  }
}

output AZURE_RESOURCE_GROUP string = group.name
output AZURE_OPENAI_ENDPOINT string = lab.outputs.endpoint
output AZURE_OPENAI_DEPLOYMENT string = lab.outputs.deployment
output FOUNDRY_PROJECT_ENDPOINT string = lab.outputs.projectEndpoint
