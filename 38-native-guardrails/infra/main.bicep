targetScope = 'subscription'

param environmentName string
param location string
param principalId string
param accountName string = ''

resource group 'Microsoft.Resources/resourceGroups@2025-04-01' = {
  name: 'rg-foundry-38-native-guardrails-${environmentName}'
  location: location
  tags: {
    SecurityControl: 'Ignore'
    SecurityExemption: 'StorageAccountKeyAccess'
    managedBy: 'foundry-lab-script'
    lab: '38-native-guardrails'
    'azd-env-name': environmentName
  }
}

module lab 'resources.bicep' = {
  name: 'lab'
  scope: group
  params: {
    location: location
    principalId: principalId
    accountName: empty(accountName) ? 'guardrails-${uniqueString(group.id)}' : accountName
  }
}

output AZURE_RESOURCE_GROUP string = group.name
output AZURE_OPENAI_ENDPOINT string = lab.outputs.endpoint
output AZURE_OPENAI_DEPLOYMENT string = lab.outputs.deployment
output ACCOUNT_RESOURCE_ID string = lab.outputs.accountResourceId
output GUARDRAIL_POLICY_NAME string = lab.outputs.guardrailPolicyName
output BLOCKLIST_NAME string = lab.outputs.blocklistName
output FOUNDRY_PROJECT_ENDPOINT string = lab.outputs.projectEndpoint
output AGENT_DEPLOYMENT string = lab.outputs.agentDeployment
