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

## Deploy with azd

From this lab folder, use .NET 10, Azure CLI/Bicep, and Azure Developer CLI:

```bash
az login
azd auth login
azd env new demo
azd env set AZURE_SUBSCRIPTION_ID "<subscription-id>"
azd env set AZURE_LOCATION eastus2
azd env set AZURE_PRINCIPAL_ID "$(az ad signed-in-user show --query id -o tsv)"
azd up
set -a; eval "$(azd env get-values)"; set +a
dotnet run --file demo.cs
azd down --purge
```

In PowerShell, set the principal with
`azd env set AZURE_PRINCIPAL_ID (az ad signed-in-user show --query id -o tsv)`.
Load demo variables with
`azd env get-values --output json | ConvertFrom-Json -AsHashtable | ForEach-Object { foreach ($key in $_.Keys) { [Environment]::SetEnvironmentVariable($key, $_[$key], 'Process') } }`.

The postprovision hook requires the shared `tools/azd-hooks.cs` from the azd
pilot. `azd up` provisions only unless `RUN_LIVE_DEMO` is set to `true`.
The resource group is `rg-foundry-13-agent-orchestrations-<environment>`.
Do not mix azd and the saved lifecycle tools for the same resource group.
`azd down --purge` deletes the azd environment's resources.

## .NET 10 file-based apps

Run these commands from this folder. No project file, NuGet package, or live
Azure resource is needed to restore, build, or run the offline tests. The apps
use the project endpoint from the Bicep output, obtain a bearer token through
`az account get-access-token`, and call the Foundry chat-completions API. A live
sample requires `az login`, network access, and a deployed model.

```bash
dotnet restore demo.cs
dotnet build demo.cs
dotnet restore sequential.cs
dotnet build sequential.cs
dotnet restore concurrent_sample.cs
dotnet build concurrent_sample.cs
dotnet restore group_chat.cs
dotnet build group_chat.cs
dotnet restore magentic.cs
dotnet build magentic.cs
dotnet restore deploy_lab.cs
dotnet build deploy_lab.cs
dotnet restore cleanup.cs
dotnet build cleanup.cs
dotnet restore test_demo.cs
dotnet build test_demo.cs
dotnet restore test_deploy_lab.cs
dotnet build test_deploy_lab.cs

dotnet run --file test_demo.cs
dotnet run --file test_deploy_lab.cs
```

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

The .NET lifecycle provides saved-name, owner-tag, prepare-only, cleanup,
and explicit `--start-fresh` safeguards. Its commands
also run the .NET offline harnesses before deploying and then run the live demo;
they create billable resources and must not be used for offline validation.

```bash
az login
az account set --subscription "<subscription-id>"
dotnet run --file deploy_lab.cs -- --prefix "rg-foundry-student01" --location eastus2
dotnet run --file cleanup.cs
```

For a manual Bicep deployment, prepare the saved lifecycle first (copy
`accountName` from the "Lab lifecycle" line printed by the command):

```bash
dotnet run --file deploy_lab.cs -- --prefix "rg-foundry-student01" --location eastus2 --start-fresh --prepare-only
RESOURCE_GROUP="rg-foundry-student01-agent-orchestrations-demo"
ACCOUNT_NAME="<accountName-from-prepare-output>"
PRINCIPAL_ID="$(az ad signed-in-user show --query id -o tsv)"
az provider register --namespace Microsoft.CognitiveServices --wait
az group create --name "$RESOURCE_GROUP" --location eastus2 \
  --tags managedBy=foundry-lab-script lab=13-agent-orchestrations \
  SecurityControl=Ignore SecurityExemption=StorageAccountKeyAccess
az deployment group create -g "$RESOURCE_GROUP" -n agent-orchestrations-demo \
  --template-file infra/resources.bicep \
  --parameters principalId="$PRINCIPAL_ID" location=eastus2 accountName="$ACCOUNT_NAME"
```

The cleanup app prompts for the exact resource group name; `--yes` skips the
prompt. Prepare-only and cleanup use `.azure/lab-deployment.json` and do not
change shared infrastructure. For manual deployments,
read the output endpoint values directly from the deployment:

```bash
export FOUNDRY_PROJECT_ENDPOINT="$(az deployment group show -g "$RESOURCE_GROUP" \
  -n agent-orchestrations-demo --query properties.outputs.projectEndpoint.value -o tsv)"
export AZURE_OPENAI_DEPLOYMENT="$(az deployment group show -g "$RESOURCE_GROUP" \
  -n agent-orchestrations-demo --query properties.outputs.deployment.value -o tsv)"
```

## Deploy

Requires the .NET 10 SDK (10.0.300+), Azure CLI with Bicep, an interactive Azure user with resource
creation and role-assignment permissions, and Foundry project/model availability.
Bicep creates one keyless account, project, `gpt-4.1-mini` (`2025-04-14`, Global
Standard) deployment, and presenter Foundry User RBAC. Endpoints are public.

### Recommended: saved lab lifecycle

Run from this folder in Bash/Zsh. Give each student a different `STUDENT_ID`
when sharing a subscription:

```bash
az login
az account set --subscription "<subscription-id>"
STUDENT_ID="student01"
dotnet run --file deploy_lab.cs -- --prefix "rg-foundry-${STUDENT_ID}" --location eastus2
RESOURCE_GROUP="rg-foundry-${STUDENT_ID}-agent-orchestrations-demo"
export FOUNDRY_PROJECT_ENDPOINT="$(az deployment group show -g "$RESOURCE_GROUP" \
  -n agent-orchestrations-demo --query properties.outputs.projectEndpoint.value -o tsv)"
export AZURE_OPENAI_DEPLOYMENT="$(az deployment group show -g "$RESOURCE_GROUP" \
  -n agent-orchestrations-demo --query properties.outputs.deployment.value -o tsv)"
```

The helper runs the offline tests, deploys, then runs all four
live samples (billable). It generates a random account name **once**, saves it
in `.azure/lab-deployment.json` **before** testing/deploying, and passes that name
to Bicep. Repeat the same command after a failure or to update the deployment:
it reuses the saved name rather than creating another account.

Do not delete the state file or run concurrent deployments from the same lab
folder. It records the subscription, resource group, location, account name, and
outputs. Do not copy it between students. Existing groups without matching local
state and ownership tags are rejected; changing target or location requires
cleanup and a new lifecycle.

For a **clean rebuild**, delete the tracked group first, then explicitly rotate
the account name:

```bash
dotnet run --file cleanup.cs
dotnet run --file deploy_lab.cs -- --prefix "rg-foundry-${STUDENT_ID}" --location eastus2 --start-fresh
```

`--start-fresh` refuses while the group exists. Normal deployment refuses a
lifecycle marked deleted by cleanup. No restore or purge is performed, and no
purge permissions are needed. Re-export endpoints after rebuilding.

Deleting a Foundry account leaves a soft-deleted name reserved for 48 hours.
The new lifecycle avoids that name; it does not bypass subscription model quota
or service availability. If deletion was performed outside `cleanup.cs`, verify
the group is gone and use `--start-fresh`. A legacy script state without
`accountName` also requires cleanup followed by `--start-fresh`; it is never
silently migrated into an extra live account.

If deployment reports `RequestConflict` / "Another operation is in progress",
allow the current Azure operation to finish, then retry the same deployment
command **without `--start-fresh`**. Keep the saved state; do not clean up merely
to retry a partial deployment. The template creates the project before the
model deployment to avoid overlapping account child operations.

### Manual Bicep deployment using the same lifecycle

To deploy without running tests or samples, prepare the saved
name first. Preparation reads Azure account/group information but creates no
Azure resources. Use the same student ID, subscription, and location on retries
(copy `accountName` from the "Lab lifecycle" line printed by the command):

```bash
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

For a manual clean rebuild, run `dotnet run --file cleanup.cs`, then prepare with both
`--start-fresh --prepare-only` and repeat the manual commands. Manual deployment
outputs are read from Azure, not written to the local state; `cleanup.cs` still
tracks and deletes the prepared group.

This lifecycle experiment is limited to Lab 13's script and the prepared manual
commands above. The repository-wide `deploy.cs` and direct Bicep deployments
without `accountName` retain their existing deterministic naming behavior.
Other labs are unchanged. Resources created using the old manual instructions
are not adopted: inspect and delete their old group separately if necessary.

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

## Validate, costs, and cleanup

```bash
az bicep build --file infra/main.bicep --stdout > /dev/null
az bicep lint --file infra/main.bicep
az bicep build --file infra/resources.bicep --stdout > /dev/null
az bicep lint --file infra/resources.bicep
dotnet run --file test_demo.cs
dotnet run --file test_deploy_lab.cs
dotnet run --file cleanup.cs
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

- [Sequential](https://learn.microsoft.com/agent-framework/workflows/orchestrations/sequential?pivots=programming-language-python)
- [Concurrent](https://learn.microsoft.com/agent-framework/workflows/orchestrations/concurrent?pivots=programming-language-python)
- [Group Chat](https://learn.microsoft.com/agent-framework/workflows/orchestrations/group-chat?pivots=programming-language-python)
- [Magentic](https://learn.microsoft.com/agent-framework/workflows/orchestrations/magentic?pivots=programming-language-python)
- [Foundry soft delete, recovery, and purge](https://learn.microsoft.com/azure/ai-services/recover-purge-resources)
- [Feature F013](../BACKLOG.md#f013---microsoft-agent-framework-four-orchestration-patterns)
