targetScope = 'subscription'

param environmentName string
param location string
param principalId string
@description('Set ServicePrincipal for GitHub Actions OIDC.')
@allowed(['User', 'ServicePrincipal'])
param principalType string = 'User'
param deploymentName string = 'gpt-4.1-mini'

resource group 'Microsoft.Resources/resourceGroups@2025-04-01' = {
  name: 'rg-foundry-evaluation-cicd-${environmentName}'
  location: location
  tags: {
    SecurityControl: 'Ignore'
    SecurityExemption: 'StorageAccountKeyAccess'
    managedBy: 'foundry-lab-script'
    lab: '23-evaluation-cicd'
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
    deploymentName: deploymentName
  }
}

output AZURE_RESOURCE_GROUP string = group.name
output AZURE_OPENAI_ENDPOINT string = lab.outputs.endpoint
output AZURE_OPENAI_DEPLOYMENT string = lab.outputs.deployment
output FOUNDRY_PROJECT_ENDPOINT string = lab.outputs.projectEndpoint
