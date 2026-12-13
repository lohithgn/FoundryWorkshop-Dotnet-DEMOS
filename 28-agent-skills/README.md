# 28 - Agent using a reusable Foundry skill

## .NET 10 file-based app

The runnable C# entry points are `demo.cs` and `test_demo.cs`; no project or
solution file is required. From this folder, restore/build and run the offline
regression harness with:

```bash
dotnet restore demo.cs
dotnet build demo.cs
dotnet restore test_demo.cs
dotnet build test_demo.cs
dotnet run --file test_demo.cs
dotnet run --file demo.cs -- --help
dotnet run --file demo.cs -- --title "Responsible AI workshop"
```

The live command requires .NET 10, Azure CLI, `az login`, the documented project
endpoint and deployment, plus preview Skills API access. Live Azure behavior has
not been validated for the .NET implementation.

The offline harness checks the production package/contract helpers, concatenated
response text, malformed CLI options, and DELETE-only 404 cleanup handling.

Store a reusable workshop procedure in the **preview Foundry Skills API**, pin
its immutable version, and use its downloaded instructions in a real Foundry
prompt agent. This follows the direct-injection concept from
[Microsoft Learn](https://learn.microsoft.com/azure/foundry/agents/how-to/tools/skills).

## What to present

1. Open [the skill](./skills/workshop-brief/SKILL.md): YAML metadata describes when
   it applies; the body defines preparation, safe practice, cleanup, and an exact
   JSON output contract. No executable scripts are included.
2. Run [demo.cs](./demo.cs). It packages the file into a ZIP, gives the temporary
   skill a unique matching frontmatter/resource name, and uploads it to Foundry.
3. The harness downloads **that specific version**, not the mutable default,
   verifies its contents byte-for-byte in memory, and prints its version.
4. Two independent temporary agent versions receive the same title/model:
   first without the skill, then with its downloaded content added to system
   instructions. Both answers and actual token usage, when returned, are printed.
5. The skill-enabled answer must match every expected field/value with no extra
   fields. A missing marker, wrong title/checklist, invalid JSON, empty answer,
   incomplete response, or service failure exits nonzero.
6. Agent versions and the unique skill are deleted in `finally` blocks,
   including after download, inference, or validation failure.

This is **application-managed direct injection**, not autonomous discovery or a
native `skills=` option on a prompt agent. The agent executes in Foundry; the
C# harness runs locally. Skills supply reusable instructions, not new model
weights or executable tools. There is no Toolbox, MCP resource discovery,
progressive loading, hosted-container deployment, or GitHub token requirement.
The baseline is shown, not required to fail: generative output is variable and
this comparison is not a quality benchmark. The marker and checklist verify a
narrow instruction-following contract, not general correctness or safety.

## Prerequisites

- .NET 10 SDK, Azure CLI with Bicep, and `az login` as an interactive user.
- Resource creation and role-assignment permissions for deployment.
- GPT-4.1-mini `2025-04-14` GlobalStandard availability and quota in your region.
- Foundry User (formerly Azure AI User) access, assigned at account scope by the
  template, covering its project and model.
- Preview Skills API support in the selected project/region. The harness sends the
  `Foundry-Features: Skills=V1Preview` header on preview operations. A 400/404 indicating
  missing preview support is an error, not a reason to bypass skill storage and
  substitute local instructions.

Use only synthetic titles. Public networking is enabled for this workshop;
GlobalStandard processing may occur outside the resource region. API-key
authentication is disabled; `AzureCliCredential` uses your signed-in identity.

## Deploy

### azd (primary)

From this folder, authenticate with Azure, create an azd environment, set its
location and presenter object ID, then provision the infrastructure:

```bash
az login
azd auth login
azd env new agent-skills
azd env set AZURE_SUBSCRIPTION_ID "<subscription-id>"
azd env set AZURE_LOCATION eastus2
azd env set AZURE_PRINCIPAL_ID "$(az ad signed-in-user show --query id -o tsv)"
azd up
azd env get-values
set -a; eval "$(azd env get-values)"; set +a
```

The resource group is `rg-foundry-agent-skills-<env>`. The postprovision hook
writes `.azure/deployment.json`. azd exposes `FOUNDRY_PROJECT_ENDPOINT`,
`AZURE_OPENAI_ENDPOINT`, and `AZURE_OPENAI_DEPLOYMENT` for the demo.

From the repository root, run `dotnet run --file deploy.cs -- --demo 28`.

### Manual az (fallback)

From this folder:

```bash
az login
az account set --subscription "<subscription-id>"
RG=rg-foundry-agent-skills-demo
LOCATION=eastus2
PRINCIPAL_ID=$(az ad signed-in-user show --query id -o tsv)
az group create --name "$RG" --location "$LOCATION" --tags SecurityControl=Ignore SecurityExemption=StorageAccountKeyAccess
az deployment group create --name lab28 --resource-group "$RG" \
  --template-file infra/resources.bicep \
  --parameters principalId="$PRINCIPAL_ID" location="$LOCATION"
export FOUNDRY_PROJECT_ENDPOINT=$(az deployment group show -g "$RG" -n lab28 --query properties.outputs.projectEndpoint.value -o tsv)
export AZURE_OPENAI_DEPLOYMENT=$(az deployment group show -g "$RG" -n lab28 --query properties.outputs.deployment.value -o tsv)
```

## Run

From this folder:

```bash
dotnet run --file test_demo.cs
dotnet run --file demo.cs
dotnet run --file demo.cs -- --title "Responsible AI workshop"
```

Use `--debug-response` to print the complete response JSON for troubleshooting.
RBAC propagation may take several minutes; 403 is an access error, 429 indicates
quota/rate limits, and unsupported model or preview operations remain errors.
Every successful live run makes two paid model requests. No invented token
counts or current-price estimates are reported. The template creates a dedicated
Foundry account, project, model deployment, and presenter role assignment with
the repository's required resource tags.

## Offline checks

```bash
dotnet run --file test_demo.cs
az bicep build --file infra/main.bicep --stdout >/dev/null
az bicep build --file infra/resources.bicep --stdout >/dev/null
```

Tests use mocked service boundaries to check upload/download,
pinned version selection, unchanged prompts, injected instructions, exact output
validation, and cleanup on failures. These are not live Azure verification.

## Cleanup

Normal execution removes its temporary data-plane objects; infrastructure stays
deployed and can incur charges. If interrupted before cleanup completes, the
printed unique skill/agent names identify objects to remove in the project.
Do not delete someone else's objects in a shared project.

Use `azd down --purge` for the azd environment. To remove the dedicated manual
resource group, confirm the subscription and name:

```bash
az group delete --name rg-foundry-agent-skills-demo --yes
```

## Sources

- [Foundry skills, direct injection, versioning, preview, and RBAC](https://learn.microsoft.com/azure/foundry/agents/how-to/tools/skills)
- [Azure AI Projects skills CRUD sample](https://github.com/Azure/azure-sdk-for-python/blob/main/sdk/ai/azure-ai-projects/samples/skills/sample_skills_crud.py)

Some Learn examples download the default version's content. This demo calls the
version-specific content operation and never follows the default alias.
