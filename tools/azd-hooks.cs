#!/usr/bin/env dotnet
#:property TargetFramework=net10.0
#:property PublishAot=false
#:property JsonSerializerIsReflectionEnabledByDefault=true
#:include AzdOutputs.cs

using System.Diagnostics;
using System.Text.Json;

return await AzdHooks.RunAsync(args);

internal static class AzdHooks
{
    internal static async Task<int> RunAsync(string[] args)
    {
        if (args.SequenceEqual(["--self-test"]))
        {
            SelfTest();
            return 0;
        }
        if (args.Length != 1 || args[0] is not ("preprovision" or "postprovision"))
            throw new ArgumentException("Expected preprovision, postprovision, or --self-test.");
        var lab = Path.GetFileName(Environment.CurrentDirectory);
        if (lab is not ("16-structured-outputs" or "7-semantic-cache" or "36-hosted-agent"))
            throw new ArgumentException("Run the hook from a pilot lab directory.");
        if (args[0] == "preprovision")
        {
            await Dotnet("test_demo.cs");
            if (lab == "7-semantic-cache") await Dotnet("test_deploy_lab.cs");
            return 0;
        }
        if (lab == "36-hosted-agent")
        {
            var state = DeploymentState(Required);
            Directory.CreateDirectory(".azure");
            var path = Path.Combine(".azure", "deployment.json");
            await File.WriteAllTextAsync(path + ".tmp", state);
            File.Move(path + ".tmp", path, true);
        }
        foreach (var command in PostCommands(lab, Environment.GetEnvironmentVariable("RUN_LIVE_DEMO")))
            await Dotnet("demo.cs", command);
        return 0;
    }

    internal static string[][] PostCommands(string lab, string? live) =>
        lab == "36-hosted-agent"
            ? (live == "true" ? [["--publish"], ["--live-test"]] : [["--publish"]])
            : (live == "true" ? [Array.Empty<string>()] : []);

    internal static string DeploymentState(Func<string, string> read)
    {
        string[] names = ["endpoint", "deployment", "projectEndpoint", "projectResourceId",
            "registryName", "registryServer", "applicationInsightsResourceId", "workspaceId"];
        var outputs = names.ToDictionary(name => name, name => new { type = "String", value = read(AzdOutputs.Variable(name)) });
        return JsonSerializer.Serialize(new
        {
            subscription = read("AZURE_SUBSCRIPTION_ID"),
            resourceGroup = read("AZURE_RESOURCE_GROUP"), outputs
        }, new JsonSerializerOptions { WriteIndented = true }) + "\n";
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
        using var state = JsonDocument.Parse(DeploymentState(name => "test-" + name));
        if (state.RootElement.GetProperty("subscription").GetString() != "test-AZURE_SUBSCRIPTION_ID" ||
            state.RootElement.GetProperty("resourceGroup").GetString() != "test-AZURE_RESOURCE_GROUP" ||
            state.RootElement.GetProperty("outputs").GetProperty("registryName").GetProperty("value").GetString() != "test-REGISTRY_NAME" ||
            state.RootElement.GetProperty("outputs").EnumerateObject().Count() != 8 ||
            state.RootElement.GetProperty("outputs").GetProperty("projectEndpoint").GetProperty("type").GetString() != "String")
            throw new InvalidOperationException("Deployment state compatibility failed.");
        foreach (var lab in new[] { "16-structured-outputs", "7-semantic-cache" })
        {
            if (PostCommands(lab, null).Length != 0 || PostCommands(lab, "false").Length != 0 ||
                PostCommands(lab, "true") is not [{ Length: 0 }])
                throw new InvalidOperationException("Live demo must be opt-in.");
        }
        if (PostCommands("36-hosted-agent", null) is not [["--publish"]] ||
            PostCommands("36-hosted-agent", "true") is not [["--publish"], ["--live-test"]])
            throw new InvalidOperationException("Hosted publication must precede optional live testing.");
        Console.WriteLine("PASS: deployment state shape and postprovision command ordering (no Azure calls).");
    }
}
