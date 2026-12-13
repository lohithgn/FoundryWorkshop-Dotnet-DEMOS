targetScope = 'subscription'

param environmentName string
param location string
param principalId string
param accountName string = ''
param projectName string = 'evaluation-optimizer'
param deploymentName string = 'gpt-4.1-mini'
param optimizationDeploymentName string = 'gpt-5'
param capacity string = '10'

resource group 'Microsoft.Resources/resourceGroups@2025-04-01' = {
  name: 'rg-foundry-44-evaluation-optimizer-${environmentName}'
  location: location
  tags: {
    SecurityControl: 'Ignore'
    SecurityExemption: 'StorageAccountKeyAccess'
    managedBy: 'foundry-lab-script'
    lab: '44-evaluation-optimizer'
    'azd-env-name': environmentName
  }
}

module lab 'resources.bicep' = {
  name: 'lab'
  scope: group
  params: {
    location: location
    principalId: principalId
    accountName: empty(accountName) ? 'foundry-optimizer-${uniqueString(group.id)}' : accountName
    projectName: projectName
    deploymentName: deploymentName
    optimizationDeploymentName: optimizationDeploymentName
    capacity: int(capacity)
  }
}

output AZURE_RESOURCE_GROUP string = group.name
output AZURE_OPENAI_ENDPOINT string = lab.outputs.endpoint
output AZURE_OPENAI_DEPLOYMENT string = lab.outputs.deployment
output FOUNDRY_PROJECT_ENDPOINT string = lab.outputs.projectEndpoint
output FOUNDRY_PROJECT_RESOURCE_ID string = lab.outputs.projectResourceId
output FOUNDRY_OPTIMIZATION_DEPLOYMENT string = lab.outputs.optimizationDeployment
