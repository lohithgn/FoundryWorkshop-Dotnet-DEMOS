targetScope = 'subscription'

param environmentName string
param location string
param principalId string
param functionLocation string = 'westus2'
param projectName string = 'document-intelligence'
param deploymentName string = 'gpt-4.1-mini'
@minValue(1)
param capacity int = 10

resource group 'Microsoft.Resources/resourceGroups@2025-04-01' = {
  name: 'rg-foundry-34-document-intelligence-${environmentName}'
  location: location
  tags: {
    SecurityControl: 'Ignore'
    SecurityExemption: 'StorageAccountKeyAccess'
    managedBy: 'foundry-lab-script'
    lab: '34-document-intelligence'
    'azd-env-name': environmentName
  }
}

module lab 'resources.bicep' = {
  name: 'lab'
  scope: group
  params: {
    location: location
    principalId: principalId
    functionLocation: functionLocation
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
output WORKSHOP_FUNCTION_RESOURCE_ID string = lab.outputs.functionResourceId
output WORKSHOP_TOOL_ENDPOINT string = lab.outputs.toolEndpoint
output DOCUMENT_INTELLIGENCE_ENDPOINT string = lab.outputs.documentIntelligenceEndpoint
