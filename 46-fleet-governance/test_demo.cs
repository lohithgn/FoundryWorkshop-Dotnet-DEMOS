#:property TargetFramework=net10.0
using System.Diagnostics;

if (!File.Exists(Path.Combine(Environment.CurrentDirectory, "demo.cs")))
    throw new DirectoryNotFoundException("Run this file from 46-fleet-governance.");
var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
foreach (var value in new[] { "run", "--file", "demo.cs", "--", "--self-test" }) start.ArgumentList.Add(value);
using var process = Process.Start(start) ?? throw new InvalidOperationException("Unable to start the file-based app test harness.");
var stdout = process.StandardOutput.ReadToEnd();
var stderr = process.StandardError.ReadToEnd();
await process.WaitForExitAsync();
Console.Write(stdout);
Console.Error.Write(stderr);
if (process.ExitCode != 0) { Environment.ExitCode = process.ExitCode; return; }
var deploymentStart = new ProcessStartInfo("dotnet") { UseShellExecute = false };
foreach (var value in new[] { "run", "--file", "deploy_lab.cs", "--", "--self-test" }) deploymentStart.ArgumentList.Add(value);
deploymentStart.Environment["AZURE_OPENAI_ENDPOINT"] = "https://stale.example";
deploymentStart.Environment["FOUNDRY_PROJECT_RESOURCE_ID"] = "stale-project";
using var deployment = Process.Start(deploymentStart) ?? throw new InvalidOperationException("Unable to start deployment environment regression.");
await deployment.WaitForExitAsync();
if (deployment.ExitCode != 0) Environment.ExitCode = deployment.ExitCode;
