targetScope = 'subscription'

param environmentName string
param location string = 'eastus2'
param principalId string
param accountName string = 'foundry-cu-${uniqueString(subscription().id, environmentName)}'
param projectName string = 'content-understanding'
param deploymentName string = 'cu-ga-completion'
param completionModel string = 'gpt-5.2'
param completionVersion string = '2025-12-11'
param embeddingDeploymentName string = 'cu-embedding'
param embeddingModel string = 'text-embedding-3-large'
param embeddingVersion string = '1'
@minValue(1)
@maxValue(10)
param capacity int = 10

resource group 'Microsoft.Resources/resourceGroups@2025-04-01' = {
  name: 'rg-foundry-content-understanding-${environmentName}'
  location: location
  tags: {
    SecurityControl: 'Ignore'
    SecurityExemption: 'StorageAccountKeyAccess'
    managedBy: 'foundry-lab-script'
    lab: '41-content-understanding'
    'azd-env-name': environmentName
  }
}

module lab 'resources.bicep' = {
  name: 'lab'
  scope: group
  params: {
    location: location
    principalId: principalId
    accountName: accountName
    projectName: projectName
    deploymentName: deploymentName
    completionModel: completionModel
    completionVersion: completionVersion
    embeddingDeploymentName: embeddingDeploymentName
    embeddingModel: embeddingModel
    embeddingVersion: embeddingVersion
    capacity: capacity
  }
}

output AZURE_RESOURCE_GROUP string = group.name
output AZURE_OPENAI_ENDPOINT string = lab.outputs.endpoint
output FOUNDRY_PROJECT_ENDPOINT string = lab.outputs.projectEndpoint
output AZURE_OPENAI_DEPLOYMENT string = lab.outputs.deployment
output AZURE_OPENAI_EMBEDDING_DEPLOYMENT string = lab.outputs.embeddingDeployment
output CU_COMPLETION_MODEL string = lab.outputs.completionModelName
output CU_EMBEDDING_MODEL string = lab.outputs.embeddingModelName
output FOUNDRY_PROJECT_RESOURCE_ID string = lab.outputs.projectResourceId
output RESOURCE_LOCATION string = lab.outputs.resourceLocation
