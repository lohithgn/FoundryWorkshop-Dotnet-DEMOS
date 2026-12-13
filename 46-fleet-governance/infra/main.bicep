targetScope = 'subscription'

param environmentName string
param location string
param principalId string
param accountName string = ''
param deploymentName string = 'gpt-5.4-mini'

resource group 'Microsoft.Resources/resourceGroups@2025-04-01' = {
  name: 'rg-foundry-46-fleet-governance-${environmentName}'
  location: location
  tags: {
    SecurityControl: 'Ignore'
    SecurityExemption: 'StorageAccountKeyAccess'
    managedBy: 'foundry-lab-script'
    lab: '46-fleet-governance'
    'azd-env-name': environmentName
  }
}

module lab 'resources.bicep' = {
  name: 'lab'
  scope: group
  params: {
    location: location
    principalId: principalId
    accountName: empty(accountName) ? 'fleetgov-${uniqueString(group.id)}' : accountName
    deploymentName: deploymentName
  }
}

output AZURE_RESOURCE_GROUP string = group.name
output AZURE_OPENAI_ENDPOINT string = lab.outputs.endpoint
output AZURE_OPENAI_DEPLOYMENT string = lab.outputs.deployment
output FOUNDRY_PROJECT_ENDPOINT string = lab.outputs.projectEndpoint
output FOUNDRY_PROJECT_RESOURCE_ID string = lab.outputs.projectResourceId
output FOUNDRY_SECOND_PROJECT_ENDPOINT string = lab.outputs.secondProjectEndpoint
output FOUNDRY_SECOND_PROJECT_RESOURCE_ID string = lab.outputs.secondProjectResourceId
output APPLICATION_INSIGHTS_RESOURCE_ID string = lab.outputs.applicationInsightsResourceId
output LOG_ANALYTICS_WORKSPACE_ID string = lab.outputs.workspaceId
output FLEET_POLICY_ASSIGNMENT_ID string = lab.outputs.policyAssignmentId
output AZURE_TENANT_ID string = lab.outputs.tenantId
