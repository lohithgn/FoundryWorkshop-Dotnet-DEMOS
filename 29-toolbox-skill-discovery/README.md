# 29 - Runtime skill discovery through Foundry Toolbox

Upload three version-pinned skills to Foundry, attach them to one temporary
Toolbox, and discover them through its real MCP `resources/list` endpoint.
For three independent user requests, a Foundry-backed Responses agent sees only
discovery metadata, selects a skill, and loads its body through `resources/read`.
The live script requires exactly one relevant skill read and an exact output
contract per case. The briefing additionally requires an on-demand read of its
bundled checklist; the other requests must not load it. Instructions and output
markers are not supplied in the user request.

## What runs where

Foundry stores skills, serves the Toolbox MCP endpoint, and performs inference.
The **.NET 10 C# file-app harness (`demo.cs`) runs locally** and implements the read-only skill provider
and bounded tool loop. This is not a native `skills=` prompt-agent option, a
hosted-container deployment, or the .NET Agent Framework provider. It demonstrates
the same advertise/load progressive-disclosure mechanism over MCP Streamable HTTP
(JSON and SSE responses, initialization, session/protocol headers and termination).
It never downloads all skill bodies eagerly or falls back to local files on a
service failure. Files on disk are used only for the initial upload.

The provider follows the Foundry preview's documented `resources/list` discovery
surface; it is not a complete implementation of every MCP Skills extension
revision. Skill file URIs must use the explicit `/SKILL.md` form. Only the bundled
checklist sibling becomes readable after the relevant skill is loaded; arbitrary
URIs, path traversal and repeated/unrelated reads fail.

This deliberately small lab contains instructions and a text reference: no scripts,
external tools, or state-changing actions. A skill supplies
procedure, not model weights. Metadata itself consumes tokens; this is not a
token-savings benchmark.

## Prerequisites and costs

- .NET 10 SDK, Azure CLI/Bicep and `az login` as an interactive user.
- Resource creation and role-assignment rights; Foundry User is assigned by Bicep.
- GPT-4.1-mini `2025-04-14` GlobalStandard quota in the chosen region.
- Preview Skills API and Toolbox skill discovery support. The harness sends the
  preview feature header; the MCP server must implement resource discovery and reads.
  The C# file app pins `Azure.Identity` 1.17.1 and uses native REST.

Public endpoints and GlobalStandard processing are workshop simplifications.
Use synthetic data only. The demo makes paid model calls (normally seven, maximum
twelve); errors are not replaced with sample answers. A 400/404 for unsupported
preview operations or a missing resource list fails explicitly.

## Deploy and present

From the repository root, the shared runner discovers this folder:

The shared runner requires the azd pilot's `resources.bicep` support.

```bash
az login
dotnet run --file deploy.cs -- --subscription "<subscription-id>" --demo 29
```

### Deploy with azd

From this folder, install the Azure Developer CLI and run:

```bash
az login
azd auth login
azd env new <environment-name>
azd env set AZURE_PRINCIPAL_ID "$(az ad signed-in-user show --query id -o tsv)"
azd up
eval "$(azd env get-values)"
dotnet run --file demo.cs --framework net10.0
```

Select the subscription and location when prompted. The post-provision hook
requires the shared `tools/azd-hooks.cs` from the azd pilot. To remove the
resources, run `azd down` from this folder.

### Deploy manually

From this folder:

```bash
az login
RESOURCE_GROUP=rg-foundry-toolbox-skill-discovery-demo
PRINCIPAL_ID=$(az ad signed-in-user show --query id -o tsv)
az group create --name "$RESOURCE_GROUP" --location eastus2 --tags SecurityControl=Ignore SecurityExemption=StorageAccountKeyAccess
az deployment group create --resource-group "$RESOURCE_GROUP" --name demo \
  --template-file infra/resources.bicep --parameters principalId="$PRINCIPAL_ID"
export FOUNDRY_PROJECT_ENDPOINT=$(az deployment group show -g "$RESOURCE_GROUP" -n demo --query properties.outputs.projectEndpoint.value -o tsv)
export AZURE_OPENAI_DEPLOYMENT=$(az deployment group show -g "$RESOURCE_GROUP" -n demo --query properties.outputs.deployment.value -o tsv)
dotnet restore demo.cs
dotnet build demo.cs --framework net10.0
dotnet restore test_demo.cs
dotnet build test_demo.cs --framework net10.0
dotnet run --file test_demo.cs --framework net10.0
dotnet run --file demo.cs --framework net10.0 -- --help
# Live, paid inference only after deliberate login/deployment:
dotnet run --file demo.cs --framework net10.0
```

There is no `.csproj` or solution. Both file apps explicitly target `net10.0`;
the offline executable uses `#:include demo.cs` to test production code, not a
second implementation. `--project-endpoint` and `--deployment` override the
environment defaults (`FOUNDRY_PROJECT_ENDPOINT`, `AZURE_OPENAI_DEPLOYMENT`, or
`gpt-4.1-mini`). Help and argument validation happen before constructing a
credential; malformed arguments return 2, service/validation failures return 1.
Only `AzureCliCredential` is used, with scope `https://ai.azure.com/.default`.

If SDK 11 is the machine default, you can explicitly select an installed SDK 10
without adding a repository-wide `global.json`. For example in PowerShell:

```powershell
dotnet --list-sdks
dotnet 'C:\Program Files\dotnet\sdk\10.0.405\dotnet.dll' run --file test_demo.cs
dotnet 'C:\Program Files\dotnet\sdk\10.0.405\dotnet.dll' run --file demo.cs -- --help
```

> **Migration status:** .NET 10 file-based C# is the lab workflow. No .NET live
> Azure validation is claimed.

Show the three local skill descriptions first. In the transcript, distinguish
metadata discovery, the model's actual read request, returned skill instructions,
and checked final JSON. Each request starts without a previous response ID;
only its own tool-result continuation uses server response state.
The first request omits `previous_response_id` entirely: sending JSON `null`
causes Foundry to reject it with HTTP 400, `Expected string, got Null`.

## Validation and cleanup

```bash
dotnet run --file test_demo.cs --framework net10.0
az bicep build --file infra/main.bicep --stdout >/dev/null
az bicep lint --file infra/main.bicep
az bicep build --file infra/resources.bicep --stdout >/dev/null
az bicep lint --file infra/resources.bicep
```

Offline tests exercise production discovery, tool-loop and REST/MCP wire payloads
(including JSON/SSE) with mocked network
boundaries. They are not live discovery or instruction-following evidence.
The live harness closes the MCP session and deletes the temporary Toolbox before deleting its skills, also
on inference or MCP failure. Unique resource names are printed for manual recovery
after interruption. Model responses remain subject to service retention policies.
All cleanup actions are attempted in reverse order. A primary failure is preserved;
cleanup-only failures exit nonzero. Requests and MCP exchanges are bounded to 90
seconds, Azure connections to 15 seconds and the CLI credential process to 30
seconds; inference is never automatically retried. Infrastructure remains billable
until its dedicated resource group is deleted:

```bash
az group delete --name "$RESOURCE_GROUP" --yes
```

Confirm the selected subscription and group before deletion.

## Sources

- Wire routes were checked against the pinned [Projects 2.7.0 generated REST
  builders](https://github.com/Azure/azure-sdk-for-python/blob/azure-ai-projects_2.7.0/sdk/ai/azure-ai-projects/azure/ai/projects/operations/_operations.py):
  multipart `files` POST `/skills/{name}/versions?api-version=v1` with
  `Foundry-Features: Skills=V1Preview`; version-pinned skill references on POST
  `/toolboxes/{name}/versions?api-version=v1`; Toolbox
  `/toolboxes/{name}/versions/{version}/mcp?api-version=v1`; and project
  `/openai/v1/responses`. There is no local skill-read fallback.
- [Foundry skills, Toolbox discovery and progressive disclosure](https://learn.microsoft.com/azure/foundry/agents/how-to/tools/skills)
- [Official .NET hosted skills-provider sample (different runtime)](https://github.com/microsoft-foundry/foundry-samples/tree/main/samples/csharp/hosted-agents/agent-framework/foundry-toolbox-mcp-skills)
