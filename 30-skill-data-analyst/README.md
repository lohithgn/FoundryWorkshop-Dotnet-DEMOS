# 30 — Skill-powered CSV analyst

A standalone Foundry lab: reuse a version-pinned **instructional skill**, execute
Python in **native Code Interpreter's cloud sandbox**, and download a real report
and PNG chart. No local analysis or fabricated-artifact fallback exists.
The local harness is the **.NET 10 C# file app `demo.cs`**. Cloud
Python execution remains native Code Interpreter, not a local Python wrapper.

> **Migration status:** .NET 10 file-based C# is the lab workflow. Python-era
> evidence below is historical and does not validate the .NET port; no .NET live
> Azure validation is claimed.

## What happens

1. [SKILL.md](skills/csv-analyst/SKILL.md) defines the analysis procedure and
   artifact contract. It is not an executable tool or a Python script.
2. The application packages and uploads the skill to the **preview Foundry Skills
   API**, downloads that exact version (not the default alias), and verifies its
   bytes. It injects the downloaded text into the agent's instructions.
3. It uploads six synthetic attendance/cost CSV rows, creates a uniquely named
   native container with that input file, and attaches the built-in
   `CodeInterpreterTool` to a temporary prompt-agent version.
4. One paid Responses request, pinned to that agent version, asks the sandbox
   to calculate totals and create `report.json` and `attendance-cost.png`.
5. The harness requires completed native tool calls in its container, executed
   code, a sandbox log marker, and two distinct real container-file citations.
   The Responses request explicitly includes `code_interpreter_call.outputs` so
   the service returns execution logs; without it, the log marker may be omitted
   even when the code ran. It prints execution/citation evidence and actual token
   usage when returned.
6. It downloads both cited files through the container-content API. The actual
   JSON bytes must match the independent oracle, including the skill marker,
   all totals, grouping, integer types, and no extra/missing/duplicate fields.
   PNG signature, chunk checksums, dimensions, compressed image data and scanline
   structure are validated. Sizes and SHA-256 hashes are printed.

Expected report: **6 rows, 55 attendance instances, 95000 cents**. Agents:
25 / 50000 cents; Foundry: 30 / 45000 cents. Attendance is not unique people.
The oracle stays local and is never supplied to the model; local code validates
cloud outputs but does not perform the demo analysis or generate replacement
artifacts. PNG validation establishes a decodable image, not that every plotted
pixel semantically matches the report; inspect the downloaded chart visually.

Skill selection, version pinning, ZIP verification, instruction injection,
container lifecycle and artifact validation are **application-managed**.
This lab intentionally follows lab 28's direct-injection pattern rather than
native skill binding or automatic discovery/progressive loading. The skill
does not add model weights or executable tools; Code Interpreter is a separate
native tool. No local subprocess execution, Toolbox, MCP, or hosted agent is used.

## Prerequisites and preview caveats

- .NET 10 SDK, Azure CLI/Bicep, and `az login` as an interactive user.
- Resource deployment and role-assignment permissions; the template assigns
  Foundry User (formerly Azure AI User) to that user at account scope.
- GPT-4.1-mini `2025-04-14` GlobalStandard quota/availability in the selected
  region (default `eastus2`).
- Both preview Skills operations and native Code Interpreter, container
  creation/content/deletion and Responses agent references must be supported by
  your Foundry project/region/model. SDK method availability alone does not
  establish service support. The harness sends the preview feature header.

The C# file app pins `Azure.Identity` 1.17.1 for `AzureCliCredential` and uses
native REST for Skills, agent versions and the project OpenAI-compatible API.
Routes, preview header and request shapes were checked against the pinned
[Projects 2.7.0 generated builders](https://github.com/Azure/azure-sdk-for-python/blob/azure-ai-projects_2.7.0/sdk/ai/azure-ai-projects/azure/ai/projects/operations/_operations.py),
[preview header implementation](https://github.com/Azure/azure-sdk-for-python/blob/azure-ai-projects_2.7.0/sdk/ai/azure-ai-projects/azure/ai/projects/models/_patch.py)
and [OpenAI 3.35.1 resources](https://github.com/openai/openai-python/tree/v3.35.1/src/openai/resources).
Skill ZIP upload is multipart `files` POST `/skills/{name}/versions?api-version=v1`;
download is GET `/skills/{name}/versions/{version}/content?api-version=v1`.
Both carry `Foundry-Features: Skills=V1Preview`. Agent definitions use
`/agents/{name}/versions?api-version=v1`. Files, containers, Responses with
`agent_reference`, and cited container-file content use the project's
`/openai/v1` prefix. There is no cross-lab include or Python process.

Some current Learn examples use auto-created containers;
this lab uses an explicit container ID so its sandbox can be
deleted even if inference fails. Unsupported explicit containers or other
preview routes fail visibly; no auto-container or local fallback is attempted.

Entra authentication uses `AzureCliCredential` only; local/key authentication is
disabled in Bicep. Public networking is enabled for workshop convenience.
GlobalStandard processing may occur outside the resource region. Only synthetic
data is uploaded. The harness is noninteractive once Azure CLI login is available.

**Historical Python live retries on 2026-11-09** (pre-migration Python harness;
not .NET evidence): deployment, skill upload and native sandbox calls
completed, but an initial response omitted execution logs. After explicitly
including Code Interpreter outputs, the next response returned real logs and
calculated the expected totals, but the model did not print the required marker;
the strict gate stopped before the report and chart were verified. A subsequent
run with the marker instruction reinforced passed the complete gate: the
downloaded report contained 6 rows, 55 attendance instances and 95000 cents,
and the visually reviewed chart matched it. The sandbox corrected its initial
file path and integer serialization before producing those artifacts. The
run's resource group was verified deleted. Offline tests alone do not prove
current service availability, inference success, role propagation, or cloud
deletion support.

## Deploy and run

### Deploy with azd

From this folder, with the Azure Developer CLI, Azure CLI and .NET 10 SDK
installed:

```bash
azd auth login
az login
azd env new <environment-name>
azd up
```

Select a subscription and location when prompted. The post-provision hook
writes `.azure/deployment.json` for the shared lab tooling. Export the outputs
for the demo, which uses Azure CLI authentication:

```bash
export FOUNDRY_PROJECT_ENDPOINT="$(azd env get-value FOUNDRY_PROJECT_ENDPOINT)"
export AZURE_OPENAI_DEPLOYMENT="$(azd env get-value AZURE_OPENAI_DEPLOYMENT)"
dotnet run --file demo.cs --framework net10.0
```

To delete the resources when finished, run `azd down` from this folder.

### Shared runner or manual deployment

From the repository root, the shared runner deploys and runs this lab:

```bash
az login
dotnet run --file deploy.cs -- --subscription "<subscription-id>" --demo 30
```

The root runner discovers this folder; Bicep exposes `endpoint`, `deployment`,
and `projectEndpoint`, accepts `principalId`/`location`, and applies the
repository's `SecurityControl`/`SecurityExemption` tags.

Alternatively, deploy manually from this folder:

```bash
az login
az account set --subscription "<subscription-id>"
RG=rg-foundry-skill-data-analyst-demo
LOCATION=eastus2
PRINCIPAL_ID=$(az ad signed-in-user show --query id -o tsv)
az group create --name "$RG" --location "$LOCATION" --tags SecurityControl=Ignore SecurityExemption=StorageAccountKeyAccess
az deployment group create --name lab30 --resource-group "$RG" \
  --template-file infra/resources.bicep \
  --parameters principalId="$PRINCIPAL_ID" location="$LOCATION"
export FOUNDRY_PROJECT_ENDPOINT=$(az deployment group show -g "$RG" -n lab30 --query properties.outputs.projectEndpoint.value -o tsv)
export AZURE_OPENAI_DEPLOYMENT=$(az deployment group show -g "$RG" -n lab30 --query properties.outputs.deployment.value -o tsv)
```

Then restore, build and run the C# file apps from this folder. For an existing deployment,
set the two environment variables to its project endpoint and deployment name
instead:

```bash
dotnet --list-sdks
dotnet restore demo.cs
dotnet build demo.cs --framework net10.0
dotnet restore test_demo.cs
dotnet build test_demo.cs --framework net10.0
dotnet run --file test_demo.cs --framework net10.0
dotnet run --file demo.cs --framework net10.0 -- --help
# Live, paid inference/sandbox only after deliberate login/deployment:
dotnet run --file demo.cs --framework net10.0
dotnet run --file demo.cs --framework net10.0 -- --save-artifacts
```

No `.csproj` or solution is needed; both files explicitly target `net10.0`.
The offline harness uses `#:include demo.cs` to exercise production code.
On machines defaulting to SDK 11, an explicit SDK 10 invocation works, for example:

```powershell
dotnet 'C:\Program Files\dotnet\sdk\10.0.405\dotnet.dll' build demo.cs
dotnet 'C:\Program Files\dotnet\sdk\10.0.405\dotnet.dll' run --file test_demo.cs
dotnet 'C:\Program Files\dotnet\sdk\10.0.405\dotnet.dll' run --file demo.cs -- --help
```

`--project-endpoint` and `--deployment` override the environment defaults above.
Help and malformed arguments never construct a credential or make network calls.
Malformed arguments exit 2; service, validation and cleanup-only failures exit 1.
The Entra scope is `https://ai.azure.com/.default`, never key authentication.

Default: verified downloads remain in memory and are discarded at exit.
`--save-artifacts` retains **only verified user artifacts** in this lab's
git-ignored `.azure/artifacts/<unique-run-id>/`; no arbitrary output path is
accepted. Input CSV and skill ZIP are constructed in memory. Each run creates
unique cloud names and a fresh sandbox, so parallel runs do not share state.

Requests have 180-second read/request timeouts (15-second Azure connection and
30-second CLI credential timeouts), with automatic retries disabled. These are
per-operation bounds, not an overall wall-clock deadline. Inference is not
retried after timeout. Only the initial skill upload retries the exact
`404/NotFound: Project not found` response for up to three minutes while a newly
deployed project becomes available; it does not retry ambiguous timeouts or
other errors. Errors remain nonzero: 400/404 can mean unsupported
preview routes/model/region, 403 can mean RBAC/propagation, 429 quota/rate limits.
The original service/validation error is retained with explicit preview guidance.

## Costs and cleanup

Each live run makes one model response request and uses a **billable Code
Interpreter sandbox**, plus applicable storage/service costs. Repeated tool
calls and failed/timed-out requests can still incur charges. Check current
[Code Interpreter pricing guidance](https://learn.microsoft.com/azure/foundry/agents/how-to/tools/code-interpreter)
and your region's pricing; no price or token count is invented.

Cleanup runs in reverse order for every successfully returned object: response,
agent version, container (including generated files), uploaded CSV, and skill.
All deletions are attempted even if one fails. Cleanup-only failures exit
nonzero; when another failure already exists it is preserved and deletion
errors are printed to stderr. Infrastructure is not deleted by the script.
The container requests a 20-minute inactivity expiry as additional protection.
Abrupt termination or a creation request that times out after server acceptance
can leave resources whose IDs were never returned. Printed unique names/IDs
identify known resources for manual cleanup; expiry is not proof of deletion.

Delete only this lab's dedicated resource group after checking its actual name
from deployment output and the selected subscription:

```bash
az group delete --subscription "<subscription-id>" --name rg-foundry-skill-data-analyst-demo --yes --no-wait
```

Optionally remove locally saved user artifacts with
`rm -rf 30-skill-data-analyst/.azure/artifacts` **from the repository root**.

## Offline verification

From this folder:

```bash
dotnet run --file test_demo.cs --framework net10.0
az bicep build --file infra/main.bicep --stdout >/dev/null
az bicep lint --file infra/main.bicep
az bicep build --file infra/resources.bicep --stdout >/dev/null
az bicep lint --file infra/resources.bicep
```

Tests exercise production REST request and response/tool/citation shapes at mocked network
boundaries: pinned skill roundtrip, happy path, independent fixture oracle,
missing/failed tool evidence, malformed/foreign citations, downloaded content,
optional persistence, creation failures, cleanup failures, unique names, CLI
argument validation, native REST routes, preview headers and retry classification.
They make no paid calls and never obtain an Entra token. Locally generated PNGs
exist only as offline validator fixtures; live artifacts are always downloaded
from the native container.

## Official references

- [Native Code Interpreter and container-file downloads](https://learn.microsoft.com/azure/foundry/agents/how-to/tools/code-interpreter)
- [Foundry skills and direct injection](https://learn.microsoft.com/azure/foundry/agents/how-to/tools/skills)
- [Azure AI Projects Python reference](https://learn.microsoft.com/python/api/azure-ai-projects/azure.ai.projects)
