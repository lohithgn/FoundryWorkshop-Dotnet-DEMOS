#!/usr/bin/env dotnet
#:property TargetFramework=net10.0
#:property DefineConstants=RUNNER_TESTS
#:include deploy.cs
#:include tools/AzdOutputs.cs

using System.Text.Json;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

var failures = new List<string>();
var passed = 0;
var root = Path.GetDirectoryName(Path.GetFullPath(TestSourcePath()))!;

string TestSourcePath([CallerFilePath] string sourceFile = "") => sourceFile;

void Check(string name, Action test)
{
    try
    {
        test();
        Console.WriteLine($"PASS {name}");
        passed++;
    }
    catch (Exception error)
    {
        Console.Error.WriteLine($"FAIL {name}: {error.Message}");
        failures.Add(name);
    }
}

void Assert(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException(message);
    }
}

void Equal<T>(T expected, T actual, string message)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
    {
        throw new InvalidOperationException($"{message}. Expected '{expected}', got '{actual}'.");
    }
}

void Throws<T>(Action action, string messageFragment) where T : Exception
{
    try
    {
        action();
    }
    catch (T error) when (error.Message.Contains(messageFragment, StringComparison.Ordinal))
    {
        return;
    }

    throw new InvalidOperationException($"Expected {typeof(T).Name} containing '{messageFragment}'.");
}

DirectoryInfo CreateLab(string temporaryRoot, string name)
{
    var demo = Directory.CreateDirectory(Path.Combine(temporaryRoot, name));
    Directory.CreateDirectory(Path.Combine(demo.FullName, "infra"));
    foreach (var file in new[] { "infra/main.bicep", "demo.cs", "test_demo.cs" })
    {
        File.WriteAllText(Path.Combine(demo.FullName, file), string.Empty);
    }

    return demo;
}

Check("security tag values", () =>
{
    Equal("Ignore", DeployRunner.SecurityTags["SecurityControl"], "SecurityControl");
    Equal("StorageAccountKeyAccess", DeployRunner.SecurityTags["SecurityExemption"], "SecurityExemption");
});

Check("all taggable infrastructure resources have security tags", () =>
{
    var unsupported = new HashSet<string>(StringComparer.Ordinal)
    {
        "Microsoft.Authorization/roleAssignments",
        "Microsoft.Authorization/policyAssignments",
        "Microsoft.ManagedIdentity/userAssignedIdentities/federatedIdentityCredentials",
        "Microsoft.Web/sites/functions",
        "Microsoft.Storage/storageAccounts/blobServices",
        "Microsoft.Storage/storageAccounts/blobServices/containers",
        "Microsoft.Storage/storageAccounts/managementPolicies",
        "Microsoft.Cache/redisEnterprise/databases",
        "Microsoft.ApiManagement/service/caches",
        "Microsoft.ApiManagement/service/backends",
        "Microsoft.ApiManagement/service/apis",
        "Microsoft.ApiManagement/service/apis/policies",
        "Microsoft.ApiManagement/service/apis/operations",
        "Microsoft.ApiManagement/service/apis/operations/policies",
        "Microsoft.CognitiveServices/accounts/projects/connections",
    };
    var templates = DeployRunner.Discover(root)
        .Select(DeployRunner.TemplatePath)
        .OrderBy(path => path, StringComparer.Ordinal)
        .ToList();
    Assert(templates.Count > 0, "No Bicep templates found.");
    foreach (var template in templates)
    {
        var source = File.ReadAllText(template);
        var tags = Regex.Match(source, @"(?m)^var securityTags = \{([^}]+)\}");
        Assert(tags.Success, $"{template} has no securityTags variable.");
        var entries = Regex.Matches(tags.Groups[1].Value, @"(\w+): '([^']+)'")
            .ToDictionary(match => match.Groups[1].Value, match => match.Groups[2].Value, StringComparer.Ordinal);
        Equal(DeployRunner.SecurityTags.Count, entries.Count, $"{template} tag count");
        foreach (var (key, value) in DeployRunner.SecurityTags)
        {
            Equal(value, entries[key], $"{template} {key}");
        }

        var resources = Regex.Matches(source,
            @"(?m)^resource \w+ '([^'@]+)@[^']+'( existing)? = [^\n]+\n");
        Assert(resources.Count > 0, $"{template} has no resources.");
        for (var index = 0; index < resources.Count; index++)
        {
            var resource = resources[index];
            var end = index + 1 < resources.Count ? resources[index + 1].Index : source.Length;
            var body = source[resource.Index..end];
            var tagged = Regex.IsMatch(body, @"(?m)^\s+tags: securityTags\s*$");
            var expected = resource.Groups[2].Length == 0 &&
                           !unsupported.Contains(resource.Groups[1].Value);
            Equal(expected, tagged, $"{template}: {resource.Value.Trim()}");
        }
    }
});

Check("manual resource group commands have security tags", () =>
{
    foreach (var demo in DeployRunner.Discover(root))
    {
        var readme = File.ReadAllText(Path.Combine(demo.FullName, "README.md"))
            .Replace("\\\r\n", " ", StringComparison.Ordinal)
            .Replace("\\\n", " ", StringComparison.Ordinal);
        var commands = Regex.Matches(readme, @"(?m)^az group create[^\n]*");
        Assert(commands.Count > 0, $"{demo.Name} has no documented group command.");
        foreach (Match command in commands)
        {
            Assert(command.Value.Contains("--tags", StringComparison.Ordinal), $"{demo.Name} command has no --tags.");
            foreach (var (key, value) in DeployRunner.SecurityTags)
            {
                Assert(command.Value.Contains($"{key}={value}", StringComparison.Ordinal),
                    $"{demo.Name} command is missing {key}={value}.");
            }
        }
    }
});

Check("azd output names match the runner's environment mapping", () =>
{
    Equal("AZURE_OPENAI_ENDPOINT", AzdOutputs.Variable("endpoint"), "endpoint");
    foreach (var (output, variable) in DeployRunner.OptionalOutputs)
    {
        Equal(variable, AzdOutputs.Variable(output), output);
    }
});

Check("azd-converted labs use the standard infra layout", () =>
{
    foreach (var demo in DeployRunner.Discover(root)
                 .Where(demo => File.Exists(Path.Combine(demo.FullName, "infra", "resources.bicep"))))
    {
        var infra = Path.Combine(demo.FullName, "infra");
        Assert(!Directory.Exists(Path.Combine(infra, "azd")), $"{demo.Name} still has infra/azd.");
        Assert(File.Exists(Path.Combine(infra, "main.parameters.json")), $"{demo.Name} has no infra/main.parameters.json.");
        var yaml = Path.Combine(demo.FullName, "azure.yaml");
        Assert(File.Exists(yaml), $"{demo.Name} has no azure.yaml.");
        var yamlText = File.ReadAllText(yaml);
        Assert(!Regex.IsMatch(yamlText, @"(?m)^\s+path:[ \t]*(?![ \t])(?!infra[ \t]*\r?$)"), $"{demo.Name} azure.yaml infra.path must be omitted or infra.");
        Assert(yamlText.Contains("dotnet run --file ../tools/azd-hooks.cs -- postprovision", StringComparison.Ordinal),
            $"{demo.Name} has no shared postprovision hook.");
        var wrapper = File.ReadAllText(Path.Combine(infra, "main.bicep"));
        Assert(wrapper.Contains("targetScope = 'subscription'", StringComparison.Ordinal), $"{demo.Name} wrapper is not subscription scope.");
        Assert(Regex.IsMatch(wrapper, @"(?m)^module \w+ 'resources\.bicep'"), $"{demo.Name} wrapper does not call resources.bicep.");
        var groupName = $"name: 'rg-foundry-{Regex.Replace(demo.Name, @"\A\d+-", string.Empty)}-${{environmentName}}'";
        Assert(wrapper.Contains(groupName, StringComparison.Ordinal), $"{demo.Name} wrapper group name.");
        foreach (var tag in DeployRunner.SecurityTags.Select(pair => $"{pair.Key}: '{pair.Value}'")
                     .Append("managedBy: 'foundry-lab-script'").Append($"lab: '{demo.Name}'"))
        {
            Assert(wrapper.Contains(tag, StringComparison.Ordinal), $"{demo.Name} wrapper is missing tag {tag}.");
        }
        Assert(Regex.IsMatch(wrapper, @"(?m)^output AZURE_RESOURCE_GROUP string = "),
            $"{demo.Name} wrapper does not output AZURE_RESOURCE_GROUP.");
        // tools/azd-hooks.cs rebuilds .azure/deployment.json from these lines, so every lab output must use this form.
        // Shared outputs must use the runner's variable names; lab-specific outputs may use the env var the lab reads.
        var outputs = Regex.Matches(wrapper, @"(?m)^output (\w+) \w+ = \w+\.outputs\.(\w+)\s*$");
        Assert(outputs.Count > 0, $"{demo.Name} wrapper exposes no module outputs.");
        foreach (Match output in outputs)
        {
            if (AzdOutputs.Variables.ContainsKey(output.Groups[2].Value))
            {
                Equal(AzdOutputs.Variable(output.Groups[2].Value), output.Groups[1].Value, $"{demo.Name} output {output.Groups[2].Value}");
            }
            else
            {
                Assert(Regex.IsMatch(output.Groups[1].Value, @"\A[A-Z][A-Z0-9_]*\z"),
                    $"{demo.Name} output {output.Groups[2].Value} must use an UPPER_SNAKE name, got {output.Groups[1].Value}.");
            }
        }
    }
});

Check("direct deployment uses resources.bicep when an azd wrapper owns main.bicep", () =>
{
    using var temporary = new TemporaryDirectory();
    var demo = CreateLab(temporary.Path, "0-example");
    Equal(Path.Combine(demo.FullName, "infra", "main.bicep"), DeployRunner.TemplatePath(demo), "classic layout");
    File.WriteAllText(Path.Combine(demo.FullName, "infra", "resources.bicep"), string.Empty);
    Equal(Path.Combine(demo.FullName, "infra", "resources.bicep"), DeployRunner.TemplatePath(demo), "azd layout");
    Equal(1, DeployRunner.Discover(temporary.Path).Count, "azd layout is still discovered");
});

Check("numeric discovery finds all labs without requirements markers", () =>
{
    var demos = DeployRunner.Discover(root);
    Equal(47, demos.Count, "lab count");
    Equal(0, DeployRunner.DemoNumber(demos[0]), "first lab number");
    Equal("0-model-basics", demos[0].Name, "first lab");
    Equal("46-fleet-governance", demos[^1].Name, "last lab");

    using var temporary = new TemporaryDirectory();
    var marked = Path.Combine(temporary.Path, "2-marked", "infra");
    Directory.CreateDirectory(marked);
    File.WriteAllText(Path.Combine(marked, "main.bicep"), string.Empty);
    var requirementsOnly = Path.Combine(temporary.Path, "1-requirements-only");
    Directory.CreateDirectory(requirementsOnly);
    File.WriteAllText(Path.Combine(requirementsOnly, "requirements.txt"), string.Empty);
    var discovered = DeployRunner.Discover(temporary.Path);
    Equal(1, discovered.Count, "requirements-only folders must not mark a lab");
    Equal("2-marked", discovered[0].Name, "lab identified by infrastructure");
});

Check("discovery rejects an empty root and validates file-app entrypoints", () =>
{
    using var temporary = new TemporaryDirectory();
    Throws<InvalidOperationException>(() => DeployRunner.Discover(temporary.Path), "No demo templates");
    var demoPath = Path.Combine(temporary.Path, "0-example");
    var infra = Path.Combine(demoPath, "infra");
    Directory.CreateDirectory(infra);
    File.WriteAllText(Path.Combine(infra, "main.bicep"), string.Empty);
    var demo = DeployRunner.Discover(temporary.Path)[0];
    Throws<InvalidOperationException>(() => DeployRunner.ValidateEntrypoints([demo]), "missing demo.cs");
    File.WriteAllText(Path.Combine(demoPath, "demo.cs"), string.Empty);
    Throws<InvalidOperationException>(() => DeployRunner.ValidateEntrypoints([demo]), "missing test_demo.cs");
    File.WriteAllText(Path.Combine(demoPath, "test_demo.cs"), string.Empty);
    DeployRunner.ValidateEntrypoints([demo]);
});

Check("demo selection supports numbers, exact folders and deduplicates", () =>
{
    var demos = new[]
    {
        new DirectoryInfo("1-first"),
        new DirectoryInfo("12-identity"),
        new DirectoryInfo("14-fundamentals"),
    };
    Equal(3, DeployRunner.SelectDemos(demos, []).Count, "default selection count");
    var selected = DeployRunner.SelectDemos(demos, ["14", "1-first", "14"]);
    Equal(2, selected.Count, "selection should deduplicate");
    Equal("1-first", selected[0].Name, "selection order");
    Equal("14-fundamentals", selected[1].Name, "selection folder");
    Throws<InvalidOperationException>(() => DeployRunner.SelectDemos(demos, ["missing"]), "exactly one demo");
});

Check("file-app CLI preserves defaults and repeatable selectors", () =>
{
    var defaults = DeployRunner.ParseArguments([]);
    Equal("eastus2", defaults.Location, "default location");
    Equal("rg-foundry", defaults.Prefix, "default prefix");
    Equal(0, defaults.Demos.Count, "default demo selection");
    var parsed = DeployRunner.ParseArguments([
        "--subscription", "sub", "--location=westus2", "--search-location", "centralus",
        "--prefix", "workshop_1", "--principal-id", "presenter", "--demo", "0", "--demo", "0-model-basics",
    ]);
    Equal("sub", parsed.Subscription, "subscription");
    Equal("westus2", parsed.Location, "location");
    Equal("centralus", parsed.SearchLocation, "search location");
    Equal("workshop_1", parsed.Prefix, "prefix");
    Equal("presenter", parsed.PrincipalId, "principal");
    Equal(2, parsed.Demos.Count, "repeatable demo selection");
    Throws<RunnerArgumentException>(() => DeployRunner.ParseArguments(["--prefix", "invalid value"]), "--prefix");
    Throws<RunnerArgumentException>(() => DeployRunner.ParseArguments(["--unknown"]), "unrecognized argument");
});

Check("Bicep outputs map to environment with strict validation", () =>
{
    var outputPairs = new (string Output, string Variable)[]
    {
        ("deployment", "AZURE_OPENAI_DEPLOYMENT"),
        ("reasoningDeployment", "AZURE_OPENAI_REASONING_DEPLOYMENT"),
        ("batchDeployment", "AZURE_OPENAI_BATCH_DEPLOYMENT"),
        ("embeddingDeployment", "AZURE_OPENAI_EMBEDDING_DEPLOYMENT"),
        ("projectEndpoint", "FOUNDRY_PROJECT_ENDPOINT"),
        ("toolEndpoint", "WORKSHOP_TOOL_ENDPOINT"),
        ("searchEndpoint", "AZURE_SEARCH_ENDPOINT"),
        ("agentIdentityId", "ENTRA_AGENT_ID"),
        ("contentSafetyEndpoint", "CONTENT_SAFETY_ENDPOINT"),
        ("deniedEndpoint", "WORKSHOP_DENIED_ENDPOINT"),
        ("alternateDeployment", "AZURE_OPENAI_ALTERNATE_DEPLOYMENT"),
        ("routerDeployment", "AZURE_OPENAI_ROUTER_DEPLOYMENT"),
        ("applicationInsightsConnectionString", "APPLICATIONINSIGHTS_CONNECTION_STRING"),
        ("projectResourceId", "FOUNDRY_PROJECT_RESOURCE_ID"),
        ("tenantId", "AZURE_TENANT_ID"),
        ("searchResourceId", "AZURE_SEARCH_RESOURCE_ID"),
        ("storageEndpoint", "AZURE_STORAGE_BLOB_ENDPOINT"),
        ("storageResourceId", "AZURE_STORAGE_RESOURCE_ID"),
    };
    var outputValues = new Dictionary<string, string>(StringComparer.Ordinal);
    for (var index = 0; index < outputPairs.Length; index++)
    {
        outputValues[outputPairs[index].Output] = $"value-{index}";
    }

    var outputJson = "{\"endpoint\":{\"value\":\"https://new.example/\"}," +
                     string.Join(",", outputPairs.Select((pair, index) =>
                         $"\"{pair.Output}\":{{\"value\":\"value-{index}\"}}")) + "}";
    using var document = JsonDocument.Parse(outputJson);
    var baseEnvironment = outputPairs.ToDictionary(pair => pair.Variable, _ => "stale", StringComparer.Ordinal);
    baseEnvironment["AZURE_OPENAI_ENDPOINT"] = "stale";
    baseEnvironment["PATH"] = "/bin";
    var mapped = DeployRunner.DemoEnvironment(document.RootElement, baseEnvironment);
    Equal("https://new.example/", mapped["AZURE_OPENAI_ENDPOINT"], "endpoint");
    Equal("/bin", mapped["PATH"], "base environment");
    foreach (var (output, variable) in outputPairs)
    {
        Equal(outputValues[output], mapped[variable], variable);
    }

    using var withoutDeployment = JsonDocument.Parse(
        """{"endpoint":{"value":"https://example/"}}""");
    var cleaned = DeployRunner.DemoEnvironment(withoutDeployment.RootElement,
        new Dictionary<string, string> { ["AZURE_OPENAI_DEPLOYMENT"] = "stale" });
    Assert(!cleaned.ContainsKey("AZURE_OPENAI_DEPLOYMENT"), "stale deployment was not removed");
    using var missing = JsonDocument.Parse("{}");
    Throws<InvalidOperationException>(() => DeployRunner.DemoEnvironment(missing.RootElement, new Dictionary<string, string>()),
        "endpoint");
    using var emptyOptional = JsonDocument.Parse(
        """{"endpoint":{"value":"https://example/"},"deployment":{"value":" "}}""");
    Throws<InvalidOperationException>(
        () => DeployRunner.DemoEnvironment(emptyOptional.RootElement, new Dictionary<string, string>()), "deployment");
});

Check("Demo 12 identity validation is selection-scoped and secret is never a parameter", () =>
{
    var unrelated = DeployRunner.ValidateIdentity(
        [new DirectoryInfo("20-human-approval")], new Dictionary<string, string>());
    Equal(0, unrelated.Count, "unselected identity setup");
    Throws<RunnerArgumentException>(() =>
        DeployRunner.ValidateIdentity([new DirectoryInfo("12-entra-agent-id")], new Dictionary<string, string>()),
        "setup_identity.ps1");
    var environment = new Dictionary<string, string>
    {
        ["ENTRA_TENANT_ID"] = "11111111-1111-1111-1111-111111111111",
        ["ENTRA_BLUEPRINT_CLIENT_ID"] = "22222222-2222-2222-2222-222222222222",
        ["ENTRA_AGENT_ID"] = "33333333-3333-3333-3333-333333333333",
        ["ENTRA_BLUEPRINT_SECRET"] = "test-only-secret",
    };
    var parameters = DeployRunner.ValidateIdentity([new DirectoryInfo("12-entra-agent-id")], environment);
    Equal("agentIdentityId=33333333-3333-3333-3333-333333333333", parameters["12-entra-agent-id"],
        "identity deployment parameter");
    Assert(!string.Join(" ", parameters.Values).Contains("test-only-secret", StringComparison.Ordinal),
        "identity secret was exposed");
    environment["ENTRA_AGENT_ID"] = environment["ENTRA_BLUEPRINT_CLIENT_ID"];
    Throws<RunnerArgumentException>(
        () => DeployRunner.ValidateIdentity([new DirectoryInfo("12-entra-agent-id")], environment), "child agent ID");
});

Check("region validation rejects unsupported locations before deployment", () =>
{
    using var template = JsonDocument.Parse(
        """{"parameters":{"location":{"allowedValues":["eastus"]}}}""");
    Throws<RunnerArgumentException>(
        () => DeployRunner.ValidateLocation("32-browser-runbook", "eastus2", template.RootElement), "does not support");
    DeployRunner.ValidateLocation("32-browser-runbook", "eastus", template.RootElement);
});

Check("live retry classification remains bounded to transient Azure and DNS errors", () =>
{
    foreach (var diagnostic in new[]
    {
        "openai.APIConnectionError: [Errno -3] Temporary failure in name resolution",
        "ERROR: HttpRequestException: No such host is known. (account.openai.azure.com:443)",
        "ERROR: Name or service not known (account.openai.azure.com:443)",
        "System.Net.Http.HttpRequestException: Resource temporarily unavailable\nSystem.Net.Sockets.SocketException (00000001, 8): nodename nor servname provided, or not known",
    })
    {
        Assert(DeployRunner.IsDnsFailure(diagnostic), $"DNS failure not recognized: {diagnostic}");
    }

    foreach (var diagnostic in new[]
    {
        "openai.PermissionDeniedError: Error code: 403",
        "openai.NotFoundError: Error code: 404 DeploymentNotFound",
        "ERROR: HttpRequestException: HTTP 403 Forbidden: denied",
        "Azure.RequestFailedException: Access denied.\nStatus: 403 (Forbidden)\nErrorCode: PermissionDenied",
        "System.ClientModel.ClientResultException: Service request failed.\nStatus: 403 (Forbidden)",
        "ERROR: Azure OpenAI returned 403: denied",
        "FAIL: RuntimeError: Foundry REST request failed (403): denied",
        "ERROR: Response status code does not indicate success: 403 (Forbidden).",
        "ERROR: HTTP 404 Not Found: {\"error\":{\"code\":\"DeploymentNotFound\"}}",
        "Azure.RequestFailedException: Not found.\nStatus: 404 (Not Found)\nErrorCode: DeploymentNotFound",
    })
    {
        Assert(DeployRunner.IsPropagatingFailure(diagnostic), $"propagation failure not recognized: {diagnostic}");
    }

    foreach (var diagnostic in new[]
    {
        "openai.APIConnectionError: [SSL: CERTIFICATE_VERIFY_FAILED]",
        "ERROR: HttpRequestException: The SSL connection could not be established",
        "ERROR: TaskCanceledException: The request timed out",
        "Invalid input",
        "ERROR: HTTP 401 Unauthorized",
        "ERROR: HTTP 404 Not Found: ResourceNotFound",
        "ERROR: HTTP 500: DeploymentNotFound",
        "ERROR: request 403123 failed",
    })
    {
        Assert(!DeployRunner.IsDnsFailure(diagnostic), $"non-DNS error classified as DNS: {diagnostic}");
        Assert(!DeployRunner.IsPropagatingFailure(diagnostic), $"ordinary error classified as retryable: {diagnostic}");
    }
});

Check("live retries log each attempt, stop after eleven, and do not retry unrelated errors", () =>
{
    using var temporary = new TemporaryDirectory();
    var demoPath = Path.Combine(temporary.Path, "1-example");
    Directory.CreateDirectory(Path.Combine(demoPath, ".azure"));
    var demo = new DirectoryInfo(demoPath);
    var attempts = 0;
    var sleeps = 0;
    var responses = new Queue<(int ExitCode, string Output)>(
    [
        (1, "ERROR: HttpRequestException: HTTP 403 Forbidden"),
        (0, "Answer: Hello"),
    ]);
    DeployRunner.RunLive(
        demo,
        new Dictionary<string, string>(),
        (_, _, _) =>
        {
            attempts++;
            return responses.Dequeue();
        },
        _ => sleeps++);
    Equal(2, attempts, "retry count");
    Equal(1, sleeps, "retry delay count");
    var transcript = File.ReadAllText(Path.Combine(demoPath, ".azure", "demo.log"));
    Assert(transcript.Contains("--- Attempt 1 ---", StringComparison.Ordinal), "first attempt not logged");
    Assert(transcript.Contains("Answer: Hello", StringComparison.Ordinal), "success not logged");

    attempts = 0;
    sleeps = 0;
    Throws<InvalidOperationException>(() => DeployRunner.RunLive(
        demo,
        new Dictionary<string, string>(),
        (_, _, _) =>
        {
            attempts++;
            return (1, "ERROR: Name or service not known (account.openai.azure.com:443)");
        },
        _ => sleeps++), "DNS resolution failed");
    Equal(11, attempts, "DNS retry attempt bound");
    Equal(10, sleeps, "DNS retry delay bound");
    Assert(File.ReadAllText(Path.Combine(demoPath, ".azure", "demo.log"))
        .Contains("--- Attempt 11 ---", StringComparison.Ordinal), "last failed attempt not logged");

    foreach (var diagnostic in new[]
    {
        "Azure.RequestFailedException: denied\nStatus: 403 (Forbidden)",
        "ERROR: HTTP 404: DeploymentNotFound",
    })
    {
        attempts = 0;
        sleeps = 0;
        Throws<InvalidOperationException>(() => DeployRunner.RunLive(
            demo,
            new Dictionary<string, string>(),
            (_, _, _) => { attempts++; return (1, diagnostic); },
            delay => { Equal(TimeSpan.FromSeconds(30), delay, "retry delay"); sleeps++; }), "failed");
        Equal(11, attempts, "propagation retry attempt bound");
        Equal(10, sleeps, "propagation retry delay bound");
    }

    attempts = 0;
    sleeps = 0;
    DeployRunner.RunLive(
        demo,
        new Dictionary<string, string>(),
        (_, _, _) => (++attempts == 11 ? 0 : 1, "ERROR: HTTP 403 Forbidden"),
        _ => sleeps++);
    Equal(11, attempts, "last allowed attempt may succeed");
    Equal(10, sleeps, "no delay after final success");

    attempts = 0;
    sleeps = 0;
    Throws<InvalidOperationException>(() => DeployRunner.RunLive(
        demo,
        new Dictionary<string, string>(),
        (_, _, _) =>
        {
            attempts++;
            return (1, "Invalid input");
        },
        _ => sleeps++), "failed");
    Equal(1, attempts, "non-retryable attempt count");
    Equal(0, sleeps, "non-retryable delay count");
});

Check("catalog, backlog and lab discovery stay aligned", () =>
{
    var demos = DeployRunner.Discover(root);
    var proposals = Regex.Matches(File.ReadAllText(Path.Combine(root, "demos.md")), @"(?m)^(\d+)\. ")
        .Select(match => int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture))
        .ToList();
    var features = Regex.Matches(File.ReadAllText(Path.Combine(root, "BACKLOG.md")), @"(?m)^## F(\d{3}) - ")
        .Select(match => int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture))
        .ToList();
    var expected = Enumerable.Range(0, 47).ToList();
    Assert(proposals.SequenceEqual(expected), "catalog does not enumerate labs 0-46");
    Assert(features.SequenceEqual(expected), "backlog does not enumerate labs 0-46");
    foreach (var demo in demos)
    {
        Assert(File.Exists(Path.Combine(demo.FullName, "README.md")), $"{demo.Name} is missing README.md");
    }
});

Check("installed evaluation workflow matches the portable lab workflow", () =>
{
    Equal(File.ReadAllText(Path.Combine(root, "23-evaluation-cicd", "workflow.yml")),
        File.ReadAllText(Path.Combine(root, ".github", "workflows", "foundry-evaluation.yml")),
        "installed/portable evaluation workflow");
});

Check("invalid selected lab fails before any Azure command", () =>
{
    using var temporary = new TemporaryDirectory();
    var demo = Path.Combine(temporary.Path, "1-example");
    var infra = Path.Combine(demo, "infra");
    Directory.CreateDirectory(infra);
    File.WriteAllText(Path.Combine(infra, "main.bicep"), string.Empty);
    File.WriteAllText(Path.Combine(demo, "demo.cs"), string.Empty);
    File.WriteAllText(Path.Combine(demo, "test_demo.cs"), string.Empty);
    var calls = 0;
    Throws<RunnerArgumentException>(() =>
        DeployRunner.RunWorkshop(
            DeployRunner.ParseArguments(["--demo", "99"]),
            temporary.Path,
            (_, _, _, _) =>
            {
                calls++;
                return string.Empty;
            }), "exactly one demo");
    Equal(0, calls, "Azure command count");
});

Check("selection does not require unselected C# entrypoints", () =>
{
    using var temporary = new TemporaryDirectory();
    CreateLab(temporary.Path, "1-example");
    Directory.CreateDirectory(Path.Combine(temporary.Path, "31-native-agent-memory", "infra"));
    File.WriteAllText(Path.Combine(temporary.Path, "31-native-agent-memory", "infra", "main.bicep"), string.Empty);
    var calls = 0;
    Throws<CommandFailureException>(() => DeployRunner.RunWorkshop(
        DeployRunner.ParseArguments(["--demo", "1"]), temporary.Path,
        (command, _, _, _) =>
        {
            calls++;
            Assert(command.Take(3).SequenceEqual(["az", "account", "show"]), "unexpected first command");
            throw new CommandFailureException("reached account lookup");
        }), "reached account lookup");
    Equal(1, calls, "selected lab reached account lookup");
    calls = 0;
    Throws<RunnerArgumentException>(() => DeployRunner.RunWorkshop(
        DeployRunner.ParseArguments(["--demo", "31"]), temporary.Path,
        (_, _, _, _) => { calls++; return string.Empty; }), "missing demo.cs");
    Equal(0, calls, "missing selected app must fail before Azure commands");
});

Check("identity, browser, voice and content preflight failures prevent resource changes", () =>
{
    foreach (var name in new[]
    {
        "21-permission-aware-retrieval", "31-native-agent-memory", "32-browser-runbook",
        "40-voice-agent", "41-content-understanding",
    })
    {
        using var temporary = new TemporaryDirectory();
        var demo = CreateLab(temporary.Path, name);
        var calls = new List<IReadOnlyList<string>>();
        var liveCalled = false;
        string FakeRun(IReadOnlyList<string> command, string cwd, bool capture,
            IReadOnlyDictionary<string, string>? environment)
        {
            calls.Add(command);
            if (command.Take(3).SequenceEqual(["az", "account", "show"]))
                return """{"id":"sub","name":"test","user":{"type":"user"}}""";
            if (command.Take(3).SequenceEqual(["az", "bicep", "build"]))
                return """{"resources":[{"type":"Microsoft.CognitiveServices/accounts"}],"parameters":{"location":{"allowedValues":["westus2"]}}}""";
            if (command.Contains("--preflight"))
            {
                var testIndex = calls.FindIndex(call => call.Contains(Path.Combine(demo.FullName, "test_demo.cs")));
                Assert(testIndex >= 0 && testIndex < calls.Count - 1, $"{name}: tests must precede preflight");
                Equal(demo.FullName, cwd, $"{name}: preflight working directory");
                var expected = new List<string> { "dotnet", "run", "--file", Path.Combine(demo.FullName, "demo.cs"), "--", "--preflight" };
                if (name is "40-voice-agent" or "41-content-understanding")
                    expected.AddRange(["--location", "westus2"]);
                Assert(command.SequenceEqual(expected), $"{name}: preflight arguments/location forwarding");
                throw new CommandFailureException("native preflight rejected configuration");
            }
            return string.Empty;
        }

        Throws<CommandFailureException>(() => DeployRunner.RunWorkshop(
            DeployRunner.ParseArguments(["--demo", name, "--principal-id", "presenter", "--location", "westus2"]),
            temporary.Path, FakeRun, (_, _) => liveCalled = true), "native preflight rejected");
        Equal(1, calls.Count(command => command.Contains("--preflight")), $"{name}: preflight count");
        Assert(!calls.Any(command => command.Take(2).SequenceEqual(["az", "group"]) ||
                                    command.Take(2).SequenceEqual(["az", "provider"]) ||
                                    command.Take(2).SequenceEqual(["az", "deployment"])),
            $"{name}: resource changes after preflight failure");
        Assert(!liveCalled, $"{name}: live app ran after preflight failure");
    }
});

Check("automation preflights use saved deployment outputs and gate live execution", () =>
{
    foreach (var name in new[]
    {
        "42-managed-harness-tool-search", "43-agent-routines", "44-evaluation-optimizer",
    })
    foreach (var rejectPreflight in new[] { false, true })
    {
        using var temporary = new TemporaryDirectory();
        var demo = CreateLab(temporary.Path, name);
        var project = "https://account.services.ai.azure.com/api/projects/workshop";
        var calls = new List<IReadOnlyList<string>>();
        var liveCalls = 0;
        var preflightCalls = 0;
        void CheckOutputs(IReadOnlyDictionary<string, string>? environment)
        {
            Assert(environment is not null, $"{name}: no deployment environment");
            Equal(project, environment!["FOUNDRY_PROJECT_ENDPOINT"], $"{name}: project endpoint");
            Equal("model-from-output", environment["AZURE_OPENAI_DEPLOYMENT"], $"{name}: model");
            using var saved = JsonDocument.Parse(File.ReadAllText(Path.Combine(demo.FullName, ".azure", "deployment.json")));
            Equal("sub", saved.RootElement.GetProperty("subscription").GetString(), $"{name}: saved subscription");
            Equal(project, saved.RootElement.GetProperty("outputs").GetProperty("projectEndpoint").GetProperty("value").GetString(),
                $"{name}: outputs saved before preflight/live");
        }
        string FakeRun(IReadOnlyList<string> command, string cwd, bool capture,
            IReadOnlyDictionary<string, string>? environment)
        {
            calls.Add(command);
            if (command.Take(3).SequenceEqual(["az", "account", "show"]))
                return """{"id":"sub","name":"test","user":{"type":"user"}}""";
            if (command.Take(3).SequenceEqual(["az", "bicep", "build"]))
                return """{"resources":[{"type":"Microsoft.CognitiveServices/accounts"}]}""";
            if (command.Take(4).SequenceEqual(["az", "deployment", "group", "create"]))
                return """{"endpoint":{"value":"https://example.openai.azure.com/"},"projectEndpoint":{"value":"https://account.services.ai.azure.com/api/projects/workshop"},"deployment":{"value":"model-from-output"}}""";
            if (command.Contains("--preflight"))
            {
                preflightCalls++;
                CheckOutputs(environment);
                Equal(demo.FullName, cwd, $"{name}: preflight working directory");
                Assert(command.SequenceEqual(new[] { "dotnet", "run", "--file", Path.Combine(demo.FullName, "demo.cs"), "--", "--preflight" }),
                    $"{name}: preflight command");
                var testIndex = calls.FindIndex(call => call.Contains(Path.Combine(demo.FullName, "test_demo.cs")));
                var deploymentIndex = calls.FindIndex(call => call.Take(4).SequenceEqual(["az", "deployment", "group", "create"]));
                Assert(testIndex >= 0 && testIndex < deploymentIndex && deploymentIndex < calls.Count - 1,
                    $"{name}: expected tests, deployment, saved outputs, preflight order");
                if (rejectPreflight) throw new CommandFailureException("project access denied");
            }
            return string.Empty;
        }
        void RunWorkshop() => DeployRunner.RunWorkshop(
            DeployRunner.ParseArguments(["--demo", name, "--principal-id", "presenter"]),
            temporary.Path, FakeRun, (_, environment) =>
            {
                liveCalls++;
                Equal(1, preflightCalls, $"{name}: preflight must precede live");
                CheckOutputs(environment);
            });

        if (rejectPreflight) Throws<CommandFailureException>(RunWorkshop, "project access denied");
        else RunWorkshop();
        Equal(1, preflightCalls, $"{name}: exactly one preflight");
        Equal(rejectPreflight ? 0 : 1, liveCalls, $"{name}: live must be gated on preflight success");
    }
});

Check("local file-app tests run before any deployment command", () =>
{
    using var temporary = new TemporaryDirectory();
    var demo = Path.Combine(temporary.Path, "1-example");
    Directory.CreateDirectory(Path.Combine(demo, "infra"));
    File.WriteAllText(Path.Combine(demo, "infra", "main.bicep"), string.Empty);
    File.WriteAllText(Path.Combine(demo, "demo.cs"), string.Empty);
    File.WriteAllText(Path.Combine(demo, "test_demo.cs"), string.Empty);
    var calls = new List<IReadOnlyList<string>>();
    var liveCalled = false;
    string FakeRun(
        IReadOnlyList<string> command,
        string workingDirectory,
        bool capture,
        IReadOnlyDictionary<string, string>? environment)
    {
        calls.Add(command);
        if (command.SequenceEqual(["az", "account", "show", "-o", "json"]))
        {
            return """{"id":"sub","name":"test","user":{"type":"user"}}""";
        }

        if (command.Take(3).SequenceEqual(["az", "bicep", "build"]))
        {
            return """{"resources":[]}""";
        }

        if (command.Contains(Path.Combine(demo, "test_demo.cs")))
        {
            throw new CommandFailureException("test app failed");
        }

        return string.Empty;
    }

    Throws<CommandFailureException>(() =>
        DeployRunner.RunWorkshop(
            DeployRunner.ParseArguments(["--demo", "1", "--principal-id", "presenter"]),
            temporary.Path,
            FakeRun,
            (_, _) => liveCalled = true), "test app failed");
    var testIndex = calls.FindIndex(command =>
        command.Any(argument => argument.EndsWith("test_demo.cs", StringComparison.Ordinal)));
    Assert(testIndex >= 0, "test file app was not run");
    var buildIndex = calls.FindIndex(command =>
        command.SequenceEqual(["dotnet", "build", Path.Combine(demo, "demo.cs")]));
    Assert(buildIndex >= 0 && buildIndex < testIndex, "demo must build before offline wrapper tests");
    Assert(!calls.Any(command => command.Take(3).SequenceEqual(["az", "group", "create"])),
        "resource group created after local test failure");
    Assert(!calls.Any(command => command.Take(3).SequenceEqual(["az", "provider", "register"])),
        "provider registered after local test failure");
    Assert(!liveCalled, "live app ran after local test failure");
});

Check("deployment persists outputs and maps them for the live file app", () =>
{
    using var temporary = new TemporaryDirectory();
    var demoPath = Path.Combine(temporary.Path, "1-example");
    Directory.CreateDirectory(Path.Combine(demoPath, "infra"));
    File.WriteAllText(Path.Combine(demoPath, "infra", "main.bicep"), string.Empty);
    File.WriteAllText(Path.Combine(demoPath, "demo.cs"), string.Empty);
    File.WriteAllText(Path.Combine(demoPath, "test_demo.cs"), string.Empty);
    var calls = new List<IReadOnlyList<string>>();
    var outputs = """{"endpoint":{"value":"https://example.openai.azure.com/"},"deployment":{"value":"router"}}""";
    string FakeRun(
        IReadOnlyList<string> command,
        string workingDirectory,
        bool capture,
        IReadOnlyDictionary<string, string>? environment)
    {
        calls.Add(command);
        if (command.Take(3).SequenceEqual(["az", "account", "show"]))
        {
            return """{"id":"sub","name":"test","user":{"type":"user"}}""";
        }

        if (command.Take(3).SequenceEqual(["az", "bicep", "build"]))
        {
            return """{"resources":[{"type":"Microsoft.CognitiveServices/accounts"},{"type":"Microsoft.Storage/storageAccounts"},{"type":"Microsoft.Authorization/roleAssignments"}]}""";
        }

        if (command.Take(4).SequenceEqual(["az", "deployment", "group", "create"]))
        {
            return outputs;
        }

        return string.Empty;
    }

    Dictionary<string, string>? liveEnvironment = null;
    DeployRunner.RunWorkshop(
        DeployRunner.ParseArguments(["--demo", "1", "--principal-id", "presenter"]),
        temporary.Path,
        FakeRun,
        (_, environment) => liveEnvironment = new Dictionary<string, string>(environment, StringComparer.Ordinal));
    var saved = JsonDocument.Parse(File.ReadAllText(Path.Combine(demoPath, ".azure", "deployment.json")));
    Equal("sub", saved.RootElement.GetProperty("subscription").GetString(), "saved subscription");
    Equal("rg-foundry-example-demo", saved.RootElement.GetProperty("resourceGroup").GetString(), "saved resource group");
    Equal("router", saved.RootElement.GetProperty("outputs").GetProperty("deployment").GetProperty("value").GetString(),
        "saved output");
    Equal("https://example.openai.azure.com/", liveEnvironment!["AZURE_OPENAI_ENDPOINT"], "live endpoint");
    Equal("router", liveEnvironment["AZURE_OPENAI_DEPLOYMENT"], "live deployment");
    Assert(!calls.Any(command => command.Contains("Microsoft.Authorization/roleAssignments")),
        "authorization provider should not be registered");
    var testIndex = calls.ToList().FindIndex(command =>
        command.Any(argument => argument.EndsWith("test_demo.cs", StringComparison.Ordinal)));
    var deploymentIndex = calls.ToList().FindIndex(command =>
        command.Take(4).SequenceEqual(["az", "deployment", "group", "create"]));
    Assert(testIndex >= 0 && testIndex < deploymentIndex, "local test did not precede deployment");
});

Console.WriteLine($"\n{passed} offline checks passed; {failures.Count} failed.");
return failures.Count == 0 ? 0 : 1;

file sealed class TemporaryDirectory : IDisposable
{
    internal string Path { get; } = System.IO.Path.Combine(
        System.IO.Path.GetTempPath(), $"foundry-runner-tests-{Guid.NewGuid():N}");

    internal TemporaryDirectory()
    {
        Directory.CreateDirectory(Path);
    }

    public void Dispose()
    {
        Directory.Delete(Path, recursive: true);
    }
}
