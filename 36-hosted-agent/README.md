# Lab 36 - Your custom code on the Foundry hosted runtime

## What this proves

A custom agent runs in a **Foundry-hosted container**, not in the local
demo or UI process. A real GPT-5.4 mini response proposes a pricing function call;
the container validates it, executes a read-only USD 25-per-attendee tool, and
returns a second, schema-constrained model response. Application code checks
the answer against the actual tool result.

The current hosted-agent API provisions the version automatically, creates an
agent identity, and routes requests through an authenticated Invocations endpoint
using container protocol **2.0.0**. There is no legacy application deployment or
local workflow fallback. The sample is framework-independent custom code.

## Deploy

### azd (primary)

From this lab folder, with .NET 10, Azure CLI/Bicep, and Azure Developer CLI:

```bash
az login
azd auth login
azd env new demo
azd env set AZURE_SUBSCRIPTION_ID "<subscription-id>"
azd env set AZURE_LOCATION eastus2
azd env set AZURE_PRINCIPAL_ID "$(az ad signed-in-user show --query id -o tsv)"
azd up
azd env get-values
set -a; eval "$(azd env get-values)"; set +a
```

In PowerShell, set the principal with
`azd env set AZURE_PRINCIPAL_ID (az ad signed-in-user show --query id -o tsv)`.
Load variables with
`azd env get-values --output json | ConvertFrom-Json -AsHashtable | ForEach-Object { foreach ($key in $_.Keys) { [Environment]::SetEnvironmentVariable($key, $_[$key], 'Process') } }`.

**Unlike most labs**, postprovision (`azd-hooks.cs -- postprovision --run=--publish --live=--live-test`)
writes `.azure/deployment.json` in the classic runner's shape, then always runs
`dotnet run --file demo.cs -- --publish`: this builds the container with ACR
Tasks and creates/routes the hosted-agent version. Publication's CLI commands
explicitly use the recorded azd subscription without changing the Azure CLI
default subscription. This is billable publication,
not a live invocation. Set `azd env set RUN_LIVE_DEMO true` to additionally run
`--live-test` after publication. Commands run once; if publication fails while RBAC
propagates, rerun `dotnet run --file demo.cs -- --publish` after access is ready.
Use a user principal and register the CognitiveServices, ContainerRegistry,
OperationalInsights, and Insights resource providers beforehand. Hosted runtime
and model availability depend on the subscription/region.

The resource group is `rg-foundry-hosted-agent-<environment-name>`. azd uses
the standard layout: `infra/main.bicep` is a subscription-scope wrapper
that creates the resource group and calls the unchanged resource-group template
`infra/resources.bicep` (`deploy_lab.cs` deploys that file directly). `AZURE_DEPLOYMENT_NAME` overrides the
model deployment name. Select a different azd environment if the old flow already
owns `rg-foundry-hosted-agent-demo`; never mix lifecycle tools on one group.

From the repository root, run `dotnet run --file deploy.cs -- --demo 36`.

### Manual az (fallback)

From this lab directory, after registering the providers listed above:

```bash
az login
az account set --subscription "<subscription-id>"
RG=rg-foundry-hosted-agent-demo
az group create --name "$RG" --location eastus2 --tags SecurityControl=Ignore SecurityExemption=StorageAccountKeyAccess
OUTPUTS="$(az deployment group create --resource-group "$RG" --name hosted-agent-demo \
  --template-file infra/resources.bicep \
  --parameters principalId="$(az ad signed-in-user show --query id -o tsv)" location=eastus2 \
  --query properties.outputs -o json)" &&
mkdir -p .azure &&
printf '{"subscription":"%s","resourceGroup":"%s","outputs":%s}\n' \
  "$(az account show --query id -o tsv)" "$RG" "$OUTPUTS" > .azure/deployment.json
```

Optionally add `deploymentName="<model-deployment-name>"` to the parameters.
Run `dotnet run --file demo.cs -- --publish` to publish the hosted version,
then `dotnet run --file demo.cs -- --live-test` to run the paid live gate.

The standalone alternative is `dotnet run --file deploy_lab.cs -- --prefix rg-foundry`;
it provisions, publishes, and runs live tests. Its default prefix is
`rg-foundry-student`, and it refuses to reuse a group without its
`.azure/lab-deployment.json` ownership record and matching `managedBy`/`lab`
tags. Do not pre-create a group for the standalone runner or mix lifecycle tools.

## .NET 10 file-based apps

No .NET live Azure validation is claimed.

Requires the .NET 10 SDK. The `.cs` files are independent .NET 10 file-based applications; no project
or solution file is used. The C# runtime uses the official
`Azure.AI.AgentServer.Invocations` SDK (protocol 2.0.0), listens on port **8088**,
requires Foundry's authenticated `x-agent-user-id` for state partitioning, forwards
the platform call ID and client headers, and uses `DefaultAzureCredential` for
model access. Offline regression tests exercise bounded UI and runtime body reads
(including unknown content length), request bounds, exact tool/response schemas,
pricing, durable session state, hashed user isolation, and session-ID validation.

`dotnet run --file runtime/agent.cs` starts the authenticated server and should
only be used inside a properly configured hosted container; it is not an offline
test command. The C# publisher builds `runtime/Dockerfile.net10` with the **lab
directory as build context**, so both `runtime/agent.cs` and `HostedCore.cs` are
available. Its .NET 10 SDK stage publishes the file app without AOT; the ASP.NET
10 runtime stage starts `agent.dll` on port 8088. The publisher creates the hosted
version, waits for provisioning, grants its service-created identity the existing
telemetry role, and reads back the authenticated Invocations route.

`runtime/Dockerfile.net10` is the hosted-runtime packaging; the publisher passes
it explicitly to the ACR build. No Bicep or hosting topology changes are required.

To check the container locally when Docker is available:

```bash
docker build --platform linux/amd64 -f runtime/Dockerfile.net10 -t workshop-agent:net10 .
```

Compilation, offline harnesses and Linux publish checks do not prove a live
Foundry deployment or telemetry ingestion. Those require the cloud commands
below; do not run them for offline validation.

Cloud-backed C# commands (not part of offline validation; model calls, builds, or
resource provisioning can incur charges):

```bash
dotnet run --file deploy_lab.cs -- --infra-only
dotnet run --file demo.cs -- --publish
dotnet run --file demo.cs -- --live-test
dotnet run --file ui.cs -- --port 8036
```

Unqualified `deploy_lab.cs` runs offline tests, provisions infrastructure, publishes
the .NET image, and runs live gates. `--infra-only` skips publication and live gates.
The demo publishes if its matching agent manifest is missing; all non-help demo
commands can incur charges.

The simple UI shows the actual quote, model response IDs, function call ID,
cloud sandbox instance, session marker/counter, and trace ID. A repeated session
retains its filesystem state; a new session starts independently. These are two
sessions of the same authenticated presenter, **not a two-user isolation test**.
The live gate also requires actual ingested Azure Monitor telemetry.

## Prerequisites

- .NET 10 SDK, Azure CLI with Bicep, and `az login` as a user who can create
  resources and role assignments in the selected subscription.
- Hosted-agent availability in `eastus2`, GPT-5.4 mini Global Standard quota
  (10 capacity units), and permission to run Azure Container Registry Tasks.
- A current Foundry project supporting the hosted-agent APIs. The template creates
  a dedicated account/project. Preview behavior and regional availability can change.

Azure builds the Linux/AMD64 image using ACR Tasks: **local Docker is not needed**.
No API keys, registry admin credentials, or user tokens are baked into the image.
The browser never receives an Azure access token.

To retest the persistent deployed version without rebuilding:

```bash
dotnet run --file test_demo.cs
dotnet run --file demo.cs -- --live-test
```

To publish changes to the runtime, run `dotnet run --file demo.cs -- --publish`
before retesting. Publishing a version is a paid cloud build and deployment,
not part of an ordinary UI request.

## UI

```bash
dotnet run --file ui.cs
```

Open **http://127.0.0.1:8036**:

1. Run for three attendees: observe a verified USD 75 quote.
2. Change to four and run again: USD 100, same marker, incremented visit count.
3. Select **New isolated session**, then run: a new marker and visit count 1.
4. Inspect the returned cloud execution IDs. The UI only proxies the authenticated
   cloud request; stopping the UI does not delete or stop the deployed agent.

The UI deliberately binds only to loopback and rejects cross-origin requests.
It uses the presenter's Azure CLI credentials, so do not expose it as a shared
web application or use it for production authentication.

In [Foundry](https://ai.azure.com), select the deployed `hosted-agent` project,
open **Agents**, and inspect `hosted-workshop-pricer`, its version, and traces.
Application Insights is connected using **ProjectManagedIdentity** with local
ingestion authentication disabled.

## Gates and retained evidence

Ignored `.azure/` state contains:

- `deployment.json`: actual resource outputs.
- `agent.json`: image tag, immutable agent version and endpoint read-back.
- `live-report.json`: live pricing/tool results, same-session continuity,
  separate-session state, and queried telemetry. `passed` is true only after
  all gates succeed. A timeout or cloud failure is not replaced with a local result.

Provisioning waits at most 20 minutes and trace ingestion at most 15 minutes.
First invocation can incur a cold start. A coherent answer without tool evidence,
wrong pricing, missing state isolation, or absent telemetry fails the live gate.
The sample doesn't prove cross-user authorization, scale under load, or automatic
state recovery after idling; those are outside this small exercise.

## Cost

Paid resources include model tokens, hosted runtime compute/session storage,
ACR Basic and cloud builds, and Azure Monitor ingestion/retention. Resources remain
deployed for presentation; idle behavior is not a hard spending cap.

## Local validation

From this lab directory:

```bash
az bicep build --file infra/main.bicep --stdout > /dev/null
az bicep build --file infra/resources.bicep --stdout > /dev/null
dotnet run --file test_demo.cs
```

## Cleanup

After stopping the local UI, run `azd down --purge` for the azd environment,
or delete **only this lab's** manual group:

```bash
az group delete --name rg-foundry-hosted-agent-demo --yes
```

Local files under `.azure/` remain; the next provision refreshes deployment metadata.

References:
[Hosted agents](https://learn.microsoft.com/azure/foundry/agents/concepts/hosted-agents),
[current deployment flow](https://learn.microsoft.com/azure/foundry/agents/how-to/deploy-hosted-agent),
[Invocations SDK](https://learn.microsoft.com/python/api/overview/azure/ai-agentserver-invocations-readme),
[Entra-authenticated traces](https://learn.microsoft.com/azure/foundry/observability/how-to/trace-ingestion-entra-authentication).
