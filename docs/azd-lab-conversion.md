# Converting a lab to azd

Each lab becomes its own Azure Developer CLI (azd) project. Presenters run
`cd <lab> && azd up`, which creates the lab's own environment and resource group.
Labs 16, 7, and 36 are the reference conversions. Follow this checklist for
exactly one lab folder per change.

## Rules

- **No Azure operations.** Don't run `azd up`, `azd provision`, `azd deploy`,
  `azd down`, `az deployment ...`, `az group ...`, or any command that needs a
  subscription. Validation is offline only.
- **Touch only `<lab>/`.** Don't change root files (`deploy.cs`, `test_deploy.cs`,
  `README.md`, `tools/`, `docs/`) or other labs. If the lab can't be converted
  without a root change, stop and report what is missing.
- Use .NET 10 file-based apps. Don't add projects, solutions, or Python.
- `infra/resources.bicep` must be **byte-identical** to the lab's old
  `infra/main.bicep`.
- Keep the existing C# flow working: `deploy_lab.cs`, `cleanup.cs`, the tests,
  and the README's manual commands.

## Target layout

```text
<lab>/
  azure.yaml                  # azd project (no infra.path; azd defaults to infra/), shared hooks
  infra/
    main.bicep                # generated subscription-scope wrapper
    main.parameters.json      # azd environment bindings (ARM JSON)
    resources.bicep           # the old infra/main.bicep, unchanged (git mv)
    <assets>                  # e.g. policy.xml; resolved relative to resources.bicep
```

The wrapper creates `rg-foundry-<lab-without-number>-<env>` with the tags
`SecurityControl=Ignore`, `SecurityExemption=StorageAccountKeyAccess`,
`managedBy=foundry-lab-script`, `lab=<folder>`, and `azd-env-name=<env>`. It
calls `module lab 'resources.bicep'` scoped to that group and emits
`AZURE_RESOURCE_GROUP` plus one UPPERCASE output for each template output. The
default environment name `demo` reproduces the classic group name. Every lab
output must be declared as `output <NAME> <type> = <module>.outputs.<name>`;
the hooks rebuild `.azure/deployment.json` from those lines. Root `deploy.cs`
deploys `infra/resources.bicep` when it exists, and `test_deploy.cs` checks this
layout for every converted lab.

## 1. Inspect the lab (read-only)

1. `infra/main.bicep`: note each parameter (type, default, `@allowed`) and each output.
2. `demo.cs`: note each `Environment.GetEnvironmentVariable(...)` and each read of
   `.azure/deployment.json` (for example `outputs.<name>`).
3. `deploy.cs`: check for the lab's folder name. It may have special handling,
   such as `--preflight` or `--preflight --location <loc>` before deployment, a
   `--preflight` before the live run, or lab 12's identity parameters.
4. `deploy_lab.cs`, `cleanup.cs`, `test_*.cs`, and `README.md`: find every
   reference to `infra/main.bicep`.

## 2. Generate the layout

Run from the repository root:

```bash
dotnet run --file tools/azd-scaffold.cs -- <lab> [--pretest] [--pre=ARGS]... [--run=ARGS]... [--live=ARGS]...
```

- The first run uses `git mv` to move `infra/main.bicep` to `infra/resources.bicep`
  (so history is kept), then writes `infra/main.bicep`,
  `infra/main.parameters.json`, and `azure.yaml`. Reruns are idempotent. They
  keep the hook options already in `azure.yaml` and any hand-tuned bindings in
  `main.parameters.json`. Add `--check` to fail on drift without writing. The
  generator validates everything before it moves the template, so a failed run
  leaves the lab untouched.
- `azure.yaml` always has the shared postprovision hook,
  `dotnet run --file ../tools/azd-hooks.cs -- postprovision` (plus any options).
  Keep that invocation exactly.
- `--pretest` adds a preprovision hook (`... -- preprovision`) that runs the
  lab's offline `test_*.cs` apps. Use it when the classic `deploy_lab.cs` runs
  tests before deploying (lab 7 does).
- `ARGS` is a comma-separated list of `demo.cs` arguments. `{NAME}` expands to the
  azd environment value `NAME` at hook time.
  - `--pre=ARGS` adds the preprovision hook and runs `demo.cs ARGS` there,
    after the offline `test_*.cs` apps. Use it for labs that `deploy.cs` preflights before
    deploying. For example, labs 21, 31, and 32 use `--pre=--preflight`, and
    labs 40 and 41 use `--pre=--preflight,--location,{AZURE_LOCATION}`.
  - `--run=ARGS` always runs in **postprovision**. Use it for required
    post-deployment steps, such as lab 36's `--run=--publish`.
  - `--live=ARGS` runs in postprovision only when `RUN_LIVE_DEMO=true`. Without
    it, the live step is a plain `demo.cs` run. If a preflight must run before
    the live demo (labs 42, 43, and 44), use `--live=--preflight --live=`
    (preflight, then the demo).
- Postprovision always writes `.azure/deployment.json` in the classic
  runner's shape (`{subscription, resourceGroup, outputs:{name:{type,value}}}`),
  so demos that read that file need no extra hook.

## 3. Check parameters and outputs

- **Outputs:** each output `x` becomes `AzdOutputs.Variable(x)`
  (`tools/AzdOutputs.cs`). That mapping matches `deploy.cs` `OptionalOutputs`;
  for example, `endpoint` becomes `AZURE_OPENAI_ENDPOINT` and `projectEndpoint`
  becomes `FOUNDRY_PROJECT_ENDPOINT`. Other names convert to UPPER_SNAKE.
  Confirm that every variable `demo.cs` reads either has a matching wrapper
  output or is read from `.azure/deployment.json` or set by the presenter. Don't
  rename outputs. If a demo needs a mapping that's missing from `AzdOutputs`,
  stop and report it, because that would be a root change.
- **Location:** the wrapper's `location` has no default (azd prompts for or uses
  `AZURE_LOCATION`) and copies the template's `@allowed` list. In the README, use
  the template's default region in `azd env set AZURE_LOCATION <default>` (for
  example `eastus` for lab 32 or `swedencentral` for lab 42).
- **searchLocation and similar parameters:**
  - A literal default (`'westus2'`) becomes
    `${AZURE_SEARCH_LOCATION=westus2}`.
  - A default that copies another forwarded parameter
    (`searchLocation = location`) becomes an optional wrapper parameter. When
    `AZURE_SEARCH_LOCATION` is empty, the wrapper passes `location`.
  - Other literal string parameters become `${AZURE_<UPPER_SNAKE>=<default>}`.
  - Computed or non-string defaults stay inside `resources.bicep`.
- **Required non-location parameters** must come from the azd environment. If
  the classic flow used different variable names (for example, lab 12's
  `ENTRA_*` identity values), hand-edit that binding in
  `infra/main.parameters.json` (for example `"${ENTRA_AGENT_ID}"`). Reruns keep
  it. Document the variable in the README.
- Required secure, int, bool, or object parameters without defaults aren't
  supported by the generator. Stop and report them.
- Asset paths such as `loadTextContent('policy.xml')` still resolve, because
  `resources.bicep` stays in `infra/`.

## 4. Adapt the lab's C# flow and tests

In `deploy_lab.cs`, `cleanup.cs`, and each `test_*.cs`, wherever the code
compiles, lints, or deploys the template, use `infra/resources.bicep` when it
exists and `infra/main.bicep` otherwise. Lab 7's
`SemanticCacheDeployLab.TemplatePath` and lab 36's `deploy_lab.cs` show this
pattern. Leave existence checks that only test `infra/main.bicep`; that file
still exists. Add one focused test assertion when the lab already has a
deployment test (for example, lab 7's `test_deploy_lab.cs`). Don't change the
classic resource-group name, tags, or ownership checks.

## 5. README: document deployment

Use one Deploy section: azd first, followed by a one-sentence root runner
command and the manual Azure CLI fallback. Keep lab-specific prerequisites and
parameters in both paths. The manual resource-group deployment must use
`--template-file infra/resources.bicep`. Keep cleanup in a separate section.

````markdown
## Deploy

### azd (primary)

From this lab folder, use .NET 10, Azure CLI/Bicep, and Azure Developer CLI:

```bash
az login
azd auth login
azd env new demo
azd env set AZURE_SUBSCRIPTION_ID "<subscription-id>"
azd env set AZURE_LOCATION <template-default-region>
azd env set AZURE_PRINCIPAL_ID "$(az ad signed-in-user show --query id -o tsv)"
azd up
set -a; eval "$(azd env get-values)"; set +a
```

In PowerShell, set the principal with
`azd env set AZURE_PRINCIPAL_ID (az ad signed-in-user show --query id -o tsv)`.
Load demo variables with
`azd env get-values --output json | ConvertFrom-Json -AsHashtable | ForEach-Object { foreach ($key in $_.Keys) { [Environment]::SetEnvironmentVariable($key, $_[$key], 'Process') } }`.

azd uses the standard layout: `infra/main.bicep` is a subscription-scope wrapper
that creates the resource group and calls the unchanged resource-group template
`infra/resources.bicep`. <If a preprovision hook exists: it runs the lab's offline
`test_*.cs` apps and any preflight.> `azd up` provisions only <or: always runs ...>; set
`azd env set RUN_LIVE_DEMO true` to run the live demo once after provisioning
(no automatic DNS/RBAC retries; rerun after propagation). Overrides: <list the
AZURE_* bindings with defaults and allowed values>. Use a separate environment
name if the classic flow already owns `rg-foundry-<lab>-demo`; don't mix
lifecycle tools on one group. `azd down --purge` deletes this environment's
resources.

From the repository root, run `dotnet run --file deploy.cs -- --demo <number>`.

### Manual az (fallback)

Use the lab's existing tagged `az group create`, `az deployment group create`
with `infra/resources.bicep`, and output export commands here.

## Cleanup

Use `azd down --purge` for the azd environment or
`az group delete --name <rg> --yes` for the manual resource group.
````

List the required resource providers, region constraints, and any other setup
that the lab's existing README already mentions.

## 6. Validate offline

Use the .NET 10 SDK. If `dotnet --version` doesn't report `10.0.x`, create an
**uncommitted** `global.json` at the repository root with
`dotnet new globaljson --sdk-version 10.0.405 --roll-forward latestFeature`,
and delete it before committing. Run from the repository root:

```bash
lab=<lab>
test "$(git rev-parse "origin/azd-migration:$lab/infra/main.bicep")" = "$(git hash-object "$lab/infra/resources.bicep")"
az bicep build --file "$lab/infra/resources.bicep" --stdout >/dev/null
az bicep build --file "$lab/infra/main.bicep" --stdout >/dev/null
az bicep lint --file "$lab/infra/resources.bicep"
az bicep lint --file "$lab/infra/main.bicep"
dotnet run --file tools/azd-scaffold.cs -- "$lab" --check
dotnet run --file tools/azd-hooks.cs -- --self-test
(cd "$lab" && for t in test_*.cs; do dotnet run --file "$t" || exit 1; done)
dotnet run --file test_deploy.cs
```

The first `test` line proves that `resources.bicep` is byte-identical to the old
`main.bicep`; it must succeed. The scaffold refuses to overwrite or `--check` a
wrapper without its generated header, so for a hand-written wrapper, rely on
`test_deploy.cs` (it checks the layout, tags, group name, and output names for
every lab that has `infra/resources.bicep`). If `azd` is installed, also validate `azure.yaml`
against
`https://raw.githubusercontent.com/Azure/azure-dev/main/schemas/v1.0/azure.yaml.json`
with any JSON Schema validator. Don't run `azd provision --preview`; it needs a
subscription. Finish with `git status` and confirm that only files under
`<lab>/` changed.
