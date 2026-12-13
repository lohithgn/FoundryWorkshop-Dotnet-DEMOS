# Microsoft Agent Framework - Four tiny orchestration samples

Four independent examples share one Foundry model deployment. Each pattern is
implemented in its own standalone .NET 10 file-based app; `demo.cs` selects and
runs them. Local C# workflow code orchestrates the agents; Foundry performs
inference.

This folder contains dependency-free .NET 10 file-based apps for the four
patterns, a `demo.cs` selector, lifecycle helpers, and offline test harnesses.
The C# sources use `#:include`, supported by .NET 10 SDK 10.0.300 and later.

| Pattern | .NET 10 | Super-simple scenario |
| --- | --- | --- |
| Sequential | [sequential.cs](./sequential.cs) | Writer drafts an invitation, editor shortens it |
| Concurrent | [concurrent_sample.cs](./concurrent_sample.cs) | Independently suggest a title and a snack |
| Group Chat | [group_chat.cs](./group_chat.cs) | Planner and reviewer refine a two-item agenda |
| Magentic | [magentic.cs](./magentic.cs) | Manager asks title/checklist specialists for a tiny workshop card |

"Magentic" is the framework's manager-driven pattern, not a typo for
"magnetic." No web research, tools, hosted agent deployment, database, or UI.

## .NET 10 file-based apps

Run these commands from this folder. No project file, NuGet package, or live
Azure resource is needed to restore, build, or run the offline tests. The apps
use the project endpoint from the Bicep output, obtain a bearer token through
`az account get-access-token`, and call the Foundry chat-completions API. A live
sample requires `az login`, network access, and a deployed model.

`demo.cs` runs all four workflows by default. Choose one by selector or invoke
its standalone file:

```bash
export FOUNDRY_PROJECT_ENDPOINT="https://<account>.services.ai.azure.com/api/projects/orchestration-demo"
export AZURE_OPENAI_DEPLOYMENT="gpt-4.1-mini"
dotnet run --file demo.cs -- --pattern sequential
dotnet run --file demo.cs -- --pattern concurrent
dotnet run --file demo.cs -- --pattern group-chat
dotnet run --file demo.cs -- --pattern magentic
dotnet run --file demo.cs -- --pattern all
# Standalone pattern entry points:
dotnet run --file sequential.cs
dotnet run --file concurrent_sample.cs
dotnet run --file group_chat.cs
dotnet run --file magentic.cs
```

The CLI also accepts `--project-endpoint HTTPS_URL` and `--deployment NAME`.
`FOUNDRY_PROJECT_ENDPOINT` is required; the deployment defaults to
`gpt-4.1-mini`. Use `--help` for an entry point's options. Each workflow has a
five-minute cancellation deadline. Group Chat uses round-robin turns and stops
after four assistant messages (five-round cap). Magentic asks its manager to
select specialists and is bounded to five manager rounds, two stalls, and one
reset.

## Deploy

Requires the .NET 10 SDK (10.0.300+), Azure CLI with Bicep, an interactive Azure user with resource
creation and role-assignment permissions, and Foundry project/model availability.
Bicep creates one keyless account, project, `gpt-4.1-mini` (`2025-04-14`, Global
Standard) deployment, and presenter Foundry User RBAC. Endpoints are public.

### azd (primary)

From this lab folder, use Azure Developer CLI:

```bash
az login
azd auth login
azd env new student01
azd env set AZURE_SUBSCRIPTION_ID "<subscription-id>"
azd env set AZURE_LOCATION eastus2
azd env set AZURE_PRINCIPAL_ID "$(az ad signed-in-user show --query id -o tsv)"
azd up
azd env get-values
set -a; eval "$(azd env get-values)"; set +a
```

In PowerShell, set the principal with
`azd env set AZURE_PRINCIPAL_ID (az ad signed-in-user show --query id -o tsv)`.
Load demo variables with
`azd env get-values --output json | ConvertFrom-Json -AsHashtable | ForEach-Object { foreach ($key in $_.Keys) { [Environment]::SetEnvironmentVariable($key, $_[$key], 'Process') } }`.

The resource group is `rg-foundry-agent-orchestrations-<environment>`.
`azd up` provisions only unless `RUN_LIVE_DEMO` is set to `true`. Do not mix
azd and the saved lifecycle tools for the same resource group. Choose a
student-specific environment other than `demo` to keep it separate from the
default root-runner group.

From the repository root, run `dotnet run --file deploy.cs -- --demo 13`.

### Manual az (fallback)

To deploy without running tests or samples, prepare the saved
name first. Preparation reads Azure account/group information but creates no
Azure resources. Use the same student ID, subscription, and location on retries
(copy `accountName` from the "Lab lifecycle" line printed by the command):

```bash
az login
az account set --subscription "<subscription-id>"
STUDENT_ID="student01"
dotnet run --file deploy_lab.cs -- --prefix "rg-foundry-${STUDENT_ID}" --location eastus2 --prepare-only
az provider register --namespace Microsoft.CognitiveServices --wait
RESOURCE_GROUP="rg-foundry-${STUDENT_ID}-agent-orchestrations-demo"
ACCOUNT_NAME="<accountName-from-prepare-output>"
PRINCIPAL_ID="$(az ad signed-in-user show --query id -o tsv)"
az group create --name "$RESOURCE_GROUP" --location eastus2 --tags managedBy=foundry-lab-script lab=13-agent-orchestrations SecurityControl=Ignore SecurityExemption=StorageAccountKeyAccess
az deployment group create -g "$RESOURCE_GROUP" -n demo \
  --template-file infra/resources.bicep \
  --parameters principalId="$PRINCIPAL_ID" location=eastus2 accountName="$ACCOUNT_NAME"
export FOUNDRY_PROJECT_ENDPOINT="$(az deployment group show -g "$RESOURCE_GROUP" -n demo \
  --query properties.outputs.projectEndpoint.value -o tsv)"
export AZURE_OPENAI_DEPLOYMENT="$(az deployment group show -g "$RESOURCE_GROUP" -n demo \
  --query properties.outputs.deployment.value -o tsv)"
```

Give each student a different ID. The helper saves the account name and target
in `.azure/lab-deployment.json`; do not delete or share that state file or run
concurrent deployments from the same folder. It rejects existing groups without
matching state and ownership tags. Reuse the saved name on retries. If deployment
reports `RequestConflict`, wait for the Azure operation to finish and retry
without `--start-fresh`. Deleting a Foundry account reserves its name for 48
hours; after deletion, use `--start-fresh --prepare-only` to rotate the name.

## Run one sample at a time

```bash
dotnet run --file demo.cs -- --pattern sequential
dotnet run --file demo.cs -- --pattern concurrent
dotnet run --file demo.cs -- --pattern group-chat
dotnet run --file demo.cs -- --pattern magentic
# Or run all four, also the default used by the root runner:
dotnet run --file demo.cs -- --pattern all
```

### Talk track

1. **Sequential:** writer -> editor is a fixed handoff. The editor receives prior
   output; this is not two independent prompts.
2. **Concurrent:** both agents receive the original input independently.
   Calls overlap; there is no writer/editor dependency.
3. **Group Chat:** both agents see the shared discussion. A round-robin selector
   chooses speakers, and a termination rule stops after four assistant messages,
   with a five-round safety cap.
4. **Magentic:** a model-driven manager plans, chooses specialists, checks progress,
   and produces the final card. The sample bounds coordination to five rounds,
   two stalls, and a reset limit of one. Unlike the sequential pattern, which
   specialist is called next is decided by the model.

Participant output and the final workflow output are printed. Manager choices
and exact wording aren't deterministic; limits keep this a small teaching sample,
not a promise that every live run will call specialists in the same order.
Each workflow has a five-minute local deadline; an empty/non-agent output fails.
All four can take longer than one short presentation slot; pick one at a time.

## Local validation

```bash
az bicep build --file infra/main.bicep --stdout > /dev/null
az bicep build --file infra/resources.bicep --stdout > /dev/null
dotnet run --file test_demo.cs
dotnet run --file test_deploy_lab.cs
```

Tests execute the four workflow graphs with an offline chat client.
They verify the sequential handoff, actual overlapping concurrent calls, bounded
group conversation, and manager coordination of both specialists. They do not
call Foundry.
Lifecycle tests use mocked Azure commands and temporary state to verify saved
names, retries, failure recovery, cleanup, explicit rotation, and ownership
checks; they create no Azure resources.

Each agent/manager step incurs model usage charges. Magentic needs extra planning
and progress-check calls. For 403, allow presenter RBAC to propagate; for 404,
use **projectEndpoint** and the correct deployment name. A 429 may require
increasing quota or presenting fewer patterns, not retrying continuously.

## Cleanup

Run `azd down --purge` for the azd path. For the manual path, run
`dotnet run --file cleanup.cs` from this lab folder to delete the recorded group
and update its saved lifecycle state. If you delete the group directly with
`az group delete --name "$RESOURCE_GROUP" --yes`, wait until it is gone, then
run `cleanup.cs` to verify its absence and mark the saved state deleted. Before
changing student ID or subscription, prepare the next lifecycle with
`--start-fresh --prepare-only`.

- [Sequential](https://learn.microsoft.com/agent-framework/workflows/orchestrations/sequential?pivots=programming-language-python)
- [Concurrent](https://learn.microsoft.com/agent-framework/workflows/orchestrations/concurrent?pivots=programming-language-python)
- [Group Chat](https://learn.microsoft.com/agent-framework/workflows/orchestrations/group-chat?pivots=programming-language-python)
- [Magentic](https://learn.microsoft.com/agent-framework/workflows/orchestrations/magentic?pivots=programming-language-python)
- [Foundry soft delete, recovery, and purge](https://learn.microsoft.com/azure/ai-services/recover-purge-resources)
- [Feature F013](../BACKLOG.md#f013---microsoft-agent-framework-four-orchestration-patterns)
