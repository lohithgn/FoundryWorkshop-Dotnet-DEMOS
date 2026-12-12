#!/usr/bin/env dotnet
#:property TargetFramework=net10.0
#:property PublishAot=false
#:include VoiceCore.cs

using System.Diagnostics;

if (args.Contains("--help") || args.Contains("-h"))
{
    Console.WriteLine("Usage: dotnet run --file generate_audio.cs\nRegenerates assets/turn.wav with macOS say (Samantha, 145 wpm, PCM16 mono 24 kHz).");
    return 0;
}
var hasSay = Environment.GetEnvironmentVariable("PATH")?.Split(Path.PathSeparator)
    .Any(directory => File.Exists(Path.Combine(directory, "say"))) == true;
if (!OperatingSystem.IsMacOS() || !hasSay)
{
    Console.Error.WriteLine("Regeneration needs macOS say; the committed WAV works on other OSes.");
    return 1;
}
var root = Directory.GetCurrentDirectory();
var wav = Path.Combine(root, "assets", "turn.wav");
var start = new ProcessStartInfo("say") { WorkingDirectory = root, UseShellExecute = false };
foreach (var value in new[] { "-v", "Samantha", "-r", "145", "-f", Path.Combine(root, "assets", "turn.txt"),
    "-o", wav, "--file-format=WAVE", "--data-format=LEI16@24000" })
    start.ArgumentList.Add(value);
using (var process = Process.Start(start) ?? throw new InvalidOperationException("Unable to start macOS say."))
{
    await process.WaitForExitAsync();
    if (process.ExitCode != 0) throw new InvalidOperationException($"macOS say exited with status {process.ExitCode}.");
}
_ = VoiceDemo.ReadPcm(wav);
Console.WriteLine($"Regenerated {wav}.");
return 0;
