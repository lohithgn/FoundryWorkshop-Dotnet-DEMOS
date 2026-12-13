# 46 — Native two-project fleet governance

> .NET 10 file-based C# is the lab workflow. Python-era
> evidence below is historical and does not validate the .NET port; no .NET live
> Azure validation is claimed.
>
> **Historical Python status: API workflow PASS; Operate portal NOT_VERIFIED.**
> Defender/Purview remain OPTIONAL_NOT_CONFIGURED. Cloud API/trace/policy evidence
> is not visual verification of the full Control Plane experience.

Deploys **two Foundry projects**, two real persistent prompt agents, a native
external-agent registration, shared Entra-authenticated Application Insights and
an **isolated RG-scoped Azure Policy Audit assignment**. Native agents/connections
are inventoried across both projects. Actual prompt-agent invocations and an
actual synthetic external C# runtime emit OpenTelemetry spans; ingested
Azure Monitor rows are correlated by project ID, agent name, telemetry ID and run.

This is fleet governance, not a claim that every Microsoft security service or
every Foundry Control Plane portal screen has been configured.

## Prerequisites

.NET 10 SDK, Azure CLI/Bicep, signed-in Entra user with deployment, role-assignment
and RG policy-assignment rights, model quota and external-agent preview access.
All resources are eastus2; one `gpt-5.4-mini` GlobalStandard deployment at capacity
**5**, shared between the projects. Application Insights/Log Analytics are billable.
No gateway, Defender plan, Purview subscription or broad tenant identity changes.

## Deploy

### azd (primary)

Install the Azure Developer CLI, .NET 10 SDK and Azure CLI, and sign in to both
`azd` and Azure CLI as the same Entra user. From this lab directory, select the
subscription and configure an azd environment:

```bash
azd auth login
az login
azd env new <environment-name>
azd env set AZURE_SUBSCRIPTION_ID <subscription-id>
azd env set AZURE_LOCATION eastus2
azd env set AZURE_PRINCIPAL_ID <signed-in-user-object-id>
azd up
azd env get-values
```

`AZURE_LOCATION` is required. `AZURE_ACCOUNT_NAME` can optionally override the
generated account name; `AZURE_DEPLOYMENT_NAME` defaults to `gpt-5.4-mini`.
Set these with `azd env set` before provisioning, or pass `accountName` and
`deploymentName` respectively to the manual command below.
Provisioning creates `rg-foundry-fleet-governance-<environment-name>` and
the postprovision hook writes `.azure/deployment.json` for the demo.

From the repository root, run `dotnet run --file deploy.cs -- --demo 46`.

### Manual az (fallback)

From this lab directory:

```bash
az account set --subscription "<subscription-id>"
RESOURCE_GROUP="rg-foundry-fleet-governance-demo"
export AZURE_RESOURCE_GROUP="$RESOURCE_GROUP"
mkdir -p .azure
az group create --name "$RESOURCE_GROUP" --location eastus2 --tags SecurityControl=Ignore SecurityExemption=StorageAccountKeyAccess
az deployment group create --resource-group "$RESOURCE_GROUP" --template-file infra/resources.bicep \
  --parameters location=eastus2 principalId="$(az ad signed-in-user show --query id -o tsv)" \
  --query '{outputs:properties.outputs}' -o json > .azure/deployment.json
```

The standalone `deploy_lab.cs` helper is also available; it creates and records
its own group in `.azure/lab-deployment.json` and refuses unrecorded or unowned
groups and subscription/target changes. `--infra-only` deploys billable resources
without running live gates; do not pre-create its group.

## Local validation

```bash
az bicep build --file infra/main.bicep
az bicep build --file infra/resources.bicep
dotnet run --file test_demo.cs
```

## Run

After confirming subscription, location, user permissions, and charges, run:

```bash
dotnet run --file demo.cs -- --timeout 600
```

Bicep requires `location` and `principalId` (**User**); Foundry child writes are
serialized. Outputs: `endpoint`, `deployment`, `projectEndpoint`,
`projectResourceId`, `secondProjectEndpoint`, `secondProjectResourceId`,
`applicationInsightsResourceId`, `workspaceId`, `policyAssignmentId`, `tenantId`.
The demo loads the root runner's `.azure/deployment.json` format and/or common
output-to-environment mappings. Resources remain deployed for presentation.

The helper passes fresh deployment outputs to the live child process, overriding
stale inherited project/model/telemetry values. The offline harness checks this
mapping, named-agent invocation URLs, the ExternalAgents preview header, and
logical-agent IDs (separate from version IDs) used for telemetry correlation.

## Native fleet, registration and telemetry

* `AIProjectClient.agents.create_version/get_version/list` and
  `connections.list` provide actual assets in both project scopes.
* `ExternalAgentDefinition(otel_agent_id="workshop.synthetic.fleet.external")`
  with `allow_preview=True` registers the actual synthetic external runtime.
  SDK readback must retain that telemetry ID.
* Registration **does not host a runtime, proxy requests, configure APIM or apply
  gateway-based blocking**. The external runtime is the real C# function called
  under an instrumented server span, not a fake cloud agent.
* Two real native Responses API calls must complete with `36 months`.
* Azure Monitor exporter uses `AzureCliCredential`, with Application Insights
  `DisableLocalAuth=true`; the connection string is fetched in memory and never
  logged. Disk retry storage is disabled.
* Log Analytics must contain real ingested rows for every executed agent. No
  local collection, test fixture or registration readback counts as cloud telemetry.
  These are instrumented **client/external runtime spans**, not claims of complete
  Foundry server trace instrumentation. Missing ingestion is explicitly BLOCKED.
  Failed real requests can produce genuine failure traces; cloud correlation can
  PASS while the separate `nativeInvocations` gate remains BLOCKED. Full lab
  success still requires both actual prompt-agent responses to complete.

## Native isolated Azure Policy

The built-in **Azure AI Services resources should have key access disabled**
(`71ef260a-8f18-47b7-abcb-62d0673d94dc`) is assigned only to
the dedicated lab resource group, with effect **Audit**. No subscription custom
definition, broad Deny, remediation or shared resource mutation.
The demo verifies assignment scope/effect, triggers Policy Insights evaluation
and requires an actual **Compliant** state for the isolated Foundry account.
An existing assignment without evaluated state is **BLOCKED**, not compliance PASS.

## Portal-only Control Plane verification — separate, not claimed by APIs

Open the new Foundry portal in the same tenant/subscription; choose **Operate**:

1. **Assets/Agents**: verify `synthetic-fleet-operator` in `fleet-operations`,
   `synthetic-fleet-auditor` in `fleet-audit`, and `synthetic-fleet-external`.
2. Open the external registration, verify telemetry ID and new trace association;
   compare run ID against `.azure/invocations.json`.
3. Inspect fleet monitoring and compliance views and their role-aware scope.
4. Record portal screenshots separately if presenting the full UI experience.

`controlPlanePortal` remains **NOT_VERIFIED** until a human/browser actually checks
those panes. Native cross-project API inventory is **not** full UI verification.
Advanced Control Plane guardrails can require AI gateway onboarding; this lab
does not claim that RG Azure Policy is a substitute for agent-level guardrails.

## Optional Defender/Purview

Security dashboards require tenant subscriptions, onboarding and permissions.
They are **OPTIONAL_NOT_CONFIGURED** here; no fabricated security alerts or
synthetic Purview/Defender API successes. To extend in an approved tenant, follow
the Control Plane security integration documentation and use only designated
synthetic assets. Neither integration is a prerequisite for this fleet demo.

## Evidence, exit codes and current facts

`.azure/deployment.json`, `agents.json`, `external-agent.json`, `invocations.json`
and `live-report.json` are ignored. Full implemented API workflow returns 0 only
when native agents, completed native invocations, external registration, cross-project inventory, cloud
telemetry correlation and evaluated isolated policy all PASS; otherwise exit 2
with feature-specific BLOCKED evidence. Portal and optional integrations retain
their separate status even when API workflow succeeds.
Offline tests are contract tests only. No access tokens, keys or secrets are logged.

Official API facts were historically verified with Python SDK `azure-ai-projects==2.7.0`:

* [Control Plane scope and portal](https://learn.microsoft.com/azure/foundry/control-plane/overview)
* [External native registration and telemetry boundary](https://learn.microsoft.com/azure/foundry/control-plane/migrate-custom-to-external-agent)
* [Azure AI Services policy controls](https://learn.microsoft.com/azure/ai-services/security-controls-policy)
* [Policy state evaluation API](https://learn.microsoft.com/rest/api/policy/policy-states/trigger-resource-group-evaluation)
* [Azure Monitor OpenTelemetry](https://learn.microsoft.com/azure/azure-monitor/app/opentelemetry-enable)

The historical live report contains execution-specific Python evidence; it does not
establish .NET live behavior.

## Cleanup

Agents, external registration, the RG-scoped Audit assignment and Monitor
resources remain deployed; telemetry ingestion/retention can continue billing.
Stop this lab's instrumented processes and confirm the subscription and actual
group (recorded/custom targets can differ). Use `azd down --purge` for the azd
environment, or set `RESOURCE_GROUP` to the dedicated manual or
standalone-helper group and run the command below.
The helper's separately recorded group is not removed by `azd down --purge`:

```bash
az group delete --name "$RESOURCE_GROUP" --yes
```

Do not delete shared Monitor workspaces or change tenant Defender/Purview settings
to clean up this isolated lab. Local ignored reports remain after RG deletion.

## Historical Python live verification — 2026-11-03

**Historical Python validation only:** 16 offline tests passed. Actual ARM deployment and full API workflow
passed in `rg-foundry-fleet-governance-demo`, eastus2:
two native agent responses completed with the expected synthetic answer; external
registration/readback and actual external runtime completed; native two-project
inventory and **three actual Azure Monitor trace groups** correlated by exact
telemetry ID, project and run; isolated Azure Policy evaluated **Compliant**.

Current Bicep build/lint have only two **BCP036 schema-drift warnings** for
`ProjectManagedIdentity` connections; ARM accepted those connections and SDK
inventory verified them. The Operate portal remains **NOT_VERIFIED** and
Defender/Purview **OPTIONAL_NOT_CONFIGURED**, not implied by API workflow PASS.
Historical evidence: `.azure/live-report.json`; final verified run
`c8772476-9c24-4fa0-9e72-b43bdf1f4ce8`.
