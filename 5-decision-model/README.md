# Microsoft Foundry - Microsoft Decision Model

A 2-minute terminal demo: route three toy support tickets to **billing**,
**technical**, or **account** with `Microsoft-Decision-1`. This is Microsoft's
typed Decision API, not a chat model pretending to return a classification.
The script prints the selected team, expected team, latency, and toy accuracy.

> Historical live
> results below are Python-era evidence and do not validate the .NET port; no .NET
> live Azure validation is claimed.

## Deploy

Requires the .NET 10 SDK, Azure CLI with Bicep, `az login` as a user, resource
creation and role-assignment permissions, and Microsoft-Decision-1 access/quota
in the selected region. The standalone template deploys one Foundry account,
the Microsoft model (version `1`, Data Zone Standard, capacity `10`), and presenter
Foundry User RBAC. It disables API keys and uses public endpoints.

The template uses `DataZoneStandard`, which is listed for this model in East
US 2 and has quota in the tested subscription. The previous `GlobalStandard`
configuration failed with `SpecialFeatureOrQuotaIdRequired`. Model access and
quota are deployment-type-specific; changing regions alone does not guarantee
access. Data Zone Standard keeps inference within the selected data zone.
Capacity `1` deployed successfully but hit HTTP 429 during the three-ticket
live demo; the default is `10` to allow the short sequence. Capacity remains
configurable, consumes model quota, and does not guarantee absence of throttling.
The .NET app reports HTTP 429 and honors `retry-after-ms` or numeric `Retry-After`
for at most two retries per ticket, with a maximum 65-second delay per retry.
Missing or excessive retry delays and exhausted retries fail explicitly.
The same three-attempt budget also covers the specific HTTP 404
`ResourceNotFound` message `Subdomain does not map to a resource.`, with waits
of 1 and 2 seconds. Other 404 responses are not retried. Failures include the
deployment name, service response, and Azure request ID when available.

### azd (primary)

From this folder, use the Azure Developer CLI:

```bash
az login
azd auth login
azd env new <environment-name>
azd env set AZURE_SUBSCRIPTION_ID "<subscription-id>"
azd env set AZURE_LOCATION eastus2
azd env set AZURE_PRINCIPAL_ID "$(az ad signed-in-user show --query id -o tsv)"
azd up
azd env get-values
set -a; eval "$(azd env get-values)"; set +a
```

Provisioning creates billable resources in `rg-foundry-decision-model-<environment-name>`.
The postprovision hook writes `.azure/deployment.json` for the shared runner.

From the repository root, run `dotnet run --file deploy.cs -- --demo 5`.

### Manual az (fallback)

Run from this folder:

```bash
az login
az account set --subscription "<subscription-id>"
az provider register --namespace Microsoft.CognitiveServices --wait
RESOURCE_GROUP="rg-foundry-decision-model-demo"
PRINCIPAL_ID="$(az ad signed-in-user show --query id -o tsv)"
az group create --name "$RESOURCE_GROUP" --location eastus2 --tags SecurityControl=Ignore SecurityExemption=StorageAccountKeyAccess
az deployment group create --resource-group "$RESOURCE_GROUP" --name demo \
  --template-file infra/resources.bicep \
  --parameters principalId="$PRINCIPAL_ID" location=eastus2
export AZURE_OPENAI_ENDPOINT="$(az deployment group show -g "$RESOURCE_GROUP" \
  -n demo --query properties.outputs.endpoint.value -o tsv)"
export AZURE_OPENAI_DEPLOYMENT="$(az deployment group show -g "$RESOURCE_GROUP" \
  -n demo --query properties.outputs.deployment.value -o tsv)"
```

Despite the shared runner's `AZURE_OPENAI_ENDPOINT` variable name, this demo
uses the **services.ai.azure.com** endpoint and `/providers/microsoft/v1/systemone`,
not OpenAI chat completions. No project or generative model is required.

## Run and present

```bash
dotnet restore demo.cs
dotnet build demo.cs --no-restore
dotnet run --file demo.cs
dotnet run --file demo.cs -- --ticket "Please send me a copy of my invoice."
```

Show the `choice` question and its fixed criteria in the script. Run the three
examples and explain that bounded decisions differ from generated prose.
Three samples are illustrative, not evidence of production accuracy or
probability calibration. No ticket is actually routed or changed.

### Live verification on 2026-10-26

The Data Zone Standard deployment succeeded in East US 2 in
`rg-foundry-decision-model-demo`. All three example tickets selected the expected
team, and a custom invoice request selected `billing`. Actual HTTP 429 responses
required service-directed waits of approximately 29-58 seconds; allow several
minutes for this demo under the observed rate limits, even at capacity 10.
ARM reported 10 requests/minute, while observed runtime throttling was stricter.
Do not assume changing capacity guarantees the nominal request rate.
Deployment outputs and successful transcripts are retained locally in ignored
`.azure/deployment.json`, `.azure/live-default-verified.log`, and
`.azure/live-custom-verified.log`. Five offline tests and Bicep lint passed.
Resources remain deployed; inference is billable.

## Local validation

```bash
az bicep build --file infra/main.bicep --stdout > /dev/null
az bicep lint --file infra/main.bicep
az bicep build --file infra/resources.bicep --stdout > /dev/null
az bicep lint --file infra/resources.bicep
dotnet run --file test_demo.cs
```

Tests are offline. Live inference is billed and model/region availability can
change. Allow time for RBAC propagation after a 403; check the model deployment
and endpoint after a 404. On 2026-10-26, identical requests to the verified
Decision endpoint returned the subdomain-mapping 404 followed by three HTTP 200
responses without configuration changes. Correct exports therefore do not rule
out intermittent service-side routing failures. If this persists beyond the
bounded retries, retain the request ID and timestamp for Azure support rather
than repeatedly redeploying. HTTP errors and malformed decisions fail explicitly.
Use only non-sensitive tickets; don't use the model as the sole decision-maker
for consequential decisions about people.

## Cleanup

Run `azd down --purge` for the azd environment, or
`az group delete --name "$RESOURCE_GROUP" --yes` for the manual group.

- [Official model and Decision API documentation](https://learn.microsoft.com/azure/foundry/foundry-models/how-to/use-foundry-models-microsoft-decision)
- [Feature F005](../BACKLOG.md#f005---microsoft-foundry-microsoft-decision-model)
