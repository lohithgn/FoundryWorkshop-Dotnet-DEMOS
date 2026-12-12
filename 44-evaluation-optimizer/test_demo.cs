#:property TargetFramework=net10.0
using System.Diagnostics;
using System.Text.Json.Nodes;

if (!File.Exists(Path.Combine(Environment.CurrentDirectory, "demo.cs")))
    throw new DirectoryNotFoundException("Run this file from 44-evaluation-optimizer.");
var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
foreach (var value in new[] { "run", "--file", "demo.cs", "--", "--self-test" }) start.ArgumentList.Add(value);
using var process = Process.Start(start) ?? throw new InvalidOperationException("Unable to start the file-based app test harness.");
var stdout = process.StandardOutput.ReadToEnd();
var stderr = process.StandardError.ReadToEnd();
await process.WaitForExitAsync();
Console.Write(stdout);
Console.Error.Write(stderr);
if (process.ExitCode != 0) { Environment.ExitCode = process.ExitCode; return; }

var temporary = Directory.CreateTempSubdirectory("optimizer-offline-");
try
{
    File.Copy("demo.cs", Path.Combine(temporary.FullName, "demo.cs"));
    Directory.CreateDirectory(Path.Combine(temporary.FullName, "infra"));
    File.Copy(Path.Combine("infra", "main.bicep"), Path.Combine(temporary.FullName, "infra", "main.bicep"));
    var state = Directory.CreateDirectory(Path.Combine(temporary.FullName, ".azure")).FullName;
    await File.WriteAllTextAsync(Path.Combine(state, "live-report.json"),
        """{"status":"PASS","dataset_status":"PASS","evaluator_status":"PASS","optimizer_status":"PASS","blockers":[]}""");
    var failureStart = new ProcessStartInfo("dotnet") { WorkingDirectory = temporary.FullName, UseShellExecute = false,
        RedirectStandardOutput = true, RedirectStandardError = true };
    foreach (var value in new[] { "run", "--file", "demo.cs", "--", "--stage", "holdout" }) failureStart.ArgumentList.Add(value);
    foreach (var name in new[] { "AZURE_OPENAI_ENDPOINT", "FOUNDRY_PROJECT_ENDPOINT", "AZURE_OPENAI_DEPLOYMENT", "FOUNDRY_OPTIMIZATION_DEPLOYMENT" })
        failureStart.Environment.Remove(name);
    using var failure = Process.Start(failureStart) ?? throw new InvalidOperationException("Unable to start persistence regression.");
    var failureOutput = failure.StandardOutput.ReadToEndAsync();
    var failureError = failure.StandardError.ReadToEndAsync();
    await failure.WaitForExitAsync();
    var output = await failureOutput + await failureError;
    var saved = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(state, "live-report.json")))!;
    if (failure.ExitCode != 1 || saved["status"]?.ToString() != "BLOCKED"
        || saved["blockers"]?.AsArray().Single()?["feature"]?.ToString() != "preflight"
        || !output.Contains("missing endpoint", StringComparison.Ordinal))
        throw new InvalidDataException("A failed stage-only preflight must replace stale PASS evidence and exit nonzero: " + output);
    Console.WriteLine("PASS: stage-only preflight failure persists BLOCKED over an earlier PASS and exits 1.");
}
finally { temporary.Delete(recursive: true); }
