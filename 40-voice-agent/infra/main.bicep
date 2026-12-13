targetScope = 'subscription'

param environmentName string
param location string
param principalId string
param accountName string = ''
param projectName string = 'voice-agent'
@allowed(['gpt-realtime', 'gpt-realtime-2.1'])
param managedModel string = 'gpt-realtime'

resource group 'Microsoft.Resources/resourceGroups@2025-04-01' = {
  name: 'rg-foundry-40-voice-agent-${environmentName}'
  location: location
  tags: {
    SecurityControl: 'Ignore'
    SecurityExemption: 'StorageAccountKeyAccess'
    managedBy: 'foundry-lab-script'
    lab: '40-voice-agent'
    'azd-env-name': environmentName
  }
}

module lab 'resources.bicep' = {
  name: 'lab'
  scope: group
  params: {
    location: location
    principalId: principalId
    accountName: empty(accountName) ? 'foundry-voice-${uniqueString(group.id)}' : accountName
    projectName: projectName
    managedModel: managedModel
  }
}

output AZURE_RESOURCE_GROUP string = group.name
output AZURE_OPENAI_ENDPOINT string = lab.outputs.endpoint
output FOUNDRY_PROJECT_ENDPOINT string = lab.outputs.projectEndpoint
output AZURE_OPENAI_DEPLOYMENT string = lab.outputs.deployment
output FOUNDRY_PROJECT_RESOURCE_ID string = lab.outputs.projectResourceId
output AZURE_RESOURCE_LOCATION string = lab.outputs.resourceLocation
