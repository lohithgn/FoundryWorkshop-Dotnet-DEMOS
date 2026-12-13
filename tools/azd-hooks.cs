#!/usr/bin/env dotnet
#:property TargetFramework=net10.0
#:property PublishAot=false
#:property JsonSerializerIsReflectionEnabledByDefault=true

using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

return await AzdHooks.RunAsync(args);

// Shared azd hooks for every converted lab. Run from the lab folder (azd does this automatically):
//   preprovision [--run=ARGS]...
//       runs every offline test_*.cs app, then `demo.cs ARGS` for each --run (e.g. --run=--preflight).
//   postprovision [--run=ARGS]... [--live=ARGS]...
//       writes .azure/deployment.json from the wrapper outputs, runs `demo.cs ARGS` for each --run,
//       and, only when RUN_LIVE_DEMO=true, `demo.cs ARGS` for each --live (default: demo.cs once).
// ARGS are comma-separated demo arguments; {NAME} expands to azd environment value NAME,
// e.g. --run=--preflight,--location,{AZURE_LOCATION} or --run=--publish --live=--live-test.
internal static class AzdHooks
{
    internal static async Task<int> RunAsync(string[] args)
    {
        if (args.SequenceEqual(["--self-test"]))
        {
            SelfTest();
            return 0;
        }
        if (args.Length == 0 || args[0] is not ("preprovision" or "postprovision"))
            throw new ArgumentException("Expected preprovision, postprovision [--run=ARGS]... [--live=ARGS]..., or --self-test.");
        if (!File.Exists("azure.yaml") || !File.Exists(Path.Combine("infra", "resources.bicep")))
            throw new ArgumentException("Run the hook from a converted lab folder (azure.yaml and infra/resources.bicep).");
        if (args[0] == "preprovision")
        {
            var preflight = PreCommands(args[1..]).Select(command => Expand(command, Required)).ToArray();
            foreach (var test in Directory.GetFiles(".", "test_*.cs").Select(Path.GetFileName).Order(StringComparer.Ordinal))
                await Dotnet(test!);
            foreach (var command in preflight)
                await Dotnet("demo.cs", command);
            return 0;
        }
        var commands = PostCommands(args[1..], Environment.GetEnvironmentVariable("RUN_LIVE_DEMO"))
            .Select(command => Expand(command, Required)).ToArray();
        var state = DeploymentState(await File.ReadAllTextAsync(Path.Combine("infra", "main.bicep")), Required);
        Directory.CreateDirectory(".azure");
        var path = Path.Combine(".azure", "deployment.json");
        await File.WriteAllTextAsync(path + ".tmp", state);
        File.Move(path + ".tmp", path, true);
        foreach (var command in commands)
            await Dotnet("demo.cs", command);
        return 0;
    }

    internal static string[][] PreCommands(string[] options) =>
        options.Select(option => Regex.Match(option, "^--run=(.*)$") is { Success: true } match
            ? Split(match.Groups[1].Value)
            : throw new ArgumentException($"Unknown preprovision option: {option}")).ToArray();

    internal static string[] Expand(string[] command, Func<string, string> read) =>
        command.Select(value => Regex.Replace(value, @"\{(\w+)\}", match => read(match.Groups[1].Value))).ToArray();

    private static string[] Split(string value) =>
        value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    internal static string[][] PostCommands(string[] options, string? live)
    {
        var run = new List<string[]>();
        var liveRuns = new List<string[]>();
        foreach (var option in options)
        {
            var match = Regex.Match(option, "^--(run|live)=(.*)$");
            if (!match.Success) throw new ArgumentException($"Unknown postprovision option: {option}");
            (match.Groups[1].Value == "run" ? run : liveRuns).Add(Split(match.Groups[2].Value));
        }
        if (liveRuns.Count == 0) liveRuns.Add([]);
        return live == "true" ? [.. run, .. liveRuns] : [.. run];
    }

    // Rebuilds the deploy.cs `.azure/deployment.json` shape from the wrapper's `output X type = <module>.outputs.y` lines.
    internal static string DeploymentState(string wrapper, Func<string, string> read)
    {
        var outputs = new JsonObject();
        foreach (Match output in Regex.Matches(wrapper, @"(?m)^output (\w+) (\w+) = \w+\.outputs\.(\w+)\s*$"))
        {
            var value = read(output.Groups[1].Value);
            var (type, node) = output.Groups[2].Value switch
            {
                "int" => ("Int", JsonValue.Create(long.Parse(value, System.Globalization.CultureInfo.InvariantCulture))),
                "bool" => ("Bool", JsonValue.Create(bool.Parse(value))),
                "object" => ("Object", JsonNode.Parse(value)),
                "array" => ("Array", JsonNode.Parse(value)),
                _ => ("String", (JsonNode?)JsonValue.Create(value)),
            };
            outputs[output.Groups[3].Value] = new JsonObject { ["type"] = type, ["value"] = node };
        }
        if (outputs.Count == 0) throw new InvalidOperationException("The wrapper declares no lab outputs.");
        var state = new JsonObject
        {
            ["subscription"] = read("AZURE_SUBSCRIPTION_ID"),
            ["resourceGroup"] = read("AZURE_RESOURCE_GROUP"),
            ["outputs"] = outputs,
        };
        return state.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n";
    }

    private static string Required(string name) =>
        Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value :
        throw new InvalidOperationException($"Missing {name}; run this hook via azd after provisioning.");

    private static async Task Dotnet(string file, params string[] arguments)
    {
        var start = new ProcessStartInfo("dotnet") { UseShellExecute = false };
        foreach (var value in new[] { "run", "--file", file, "--" }.Concat(arguments))
            start.ArgumentList.Add(value);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Cannot start dotnet.");
        await process.WaitForExitAsync();
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"{file} failed ({process.ExitCode}); resources are retained. Rerun after correcting the error.");
    }

    private static void SelfTest()
    {
        const string wrapper = """
            output AZURE_RESOURCE_GROUP string = group.name
            output AZURE_OPENAI_ENDPOINT string = lab.outputs.endpoint
            output REGISTRY_NAME string = resources.outputs.registryName
            output CAPACITY int = lab.outputs.capacity
            """;
        using var state = JsonDocument.Parse(DeploymentState(wrapper, name => name == "CAPACITY" ? "10" : "test-" + name));
        var outputs = state.RootElement.GetProperty("outputs");
        if (state.RootElement.GetProperty("subscription").GetString() != "test-AZURE_SUBSCRIPTION_ID" ||
            state.RootElement.GetProperty("resourceGroup").GetString() != "test-AZURE_RESOURCE_GROUP" ||
            outputs.EnumerateObject().Count() != 3 ||
            outputs.GetProperty("registryName").GetProperty("value").GetString() != "test-REGISTRY_NAME" ||
            outputs.GetProperty("endpoint").GetProperty("type").GetString() != "String" ||
            outputs.GetProperty("capacity").GetProperty("value").GetInt64() != 10)
            throw new InvalidOperationException("Deployment state compatibility failed.");
        if (PostCommands([], null).Length != 0 || PostCommands([], "false").Length != 0 ||
            PostCommands([], "true") is not [{ Length: 0 }])
            throw new InvalidOperationException("Live demo must be opt-in.");
        string[] hosted = ["--run=--publish", "--live=--live-test"];
        if (PostCommands(hosted, null) is not [["--publish"]] ||
            PostCommands(hosted, "true") is not [["--publish"], ["--live-test"]] ||
            PostCommands(["--live=--a,--b"], "true") is not [["--a", "--b"]])
            throw new InvalidOperationException("Required postprovision steps must precede optional live runs.");
        if (PreCommands(["--run=--preflight,--location,{AZURE_LOCATION}"]) is not [[_, _, _] preflight] ||
            Expand(preflight, name => name == "AZURE_LOCATION" ? "eastus2" : throw new InvalidOperationException(name))
                is not ["--preflight", "--location", "eastus2"] ||
            PostCommands(["--live=--preflight", "--live="], "true") is not [["--preflight"], []])
            throw new InvalidOperationException("Preflight steps and environment expansion failed.");
        try
        {
            PostCommands(["--publish"], null);
            throw new InvalidOperationException("Unknown postprovision options must be rejected.");
        }
        catch (ArgumentException) { }
        Console.WriteLine("PASS: deployment state shape and postprovision command ordering (no Azure calls).");
    }
}
