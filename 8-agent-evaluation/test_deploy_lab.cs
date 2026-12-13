#:include deploy_lab.cs

var directory = Path.Combine(Path.GetTempPath(), $"agent-evaluation-{Guid.NewGuid():N}");
try
{
    Directory.CreateDirectory(Path.Combine(directory, "infra"));
    File.WriteAllText(Path.Combine(directory, "demo.cs"), "");
    File.WriteAllText(Path.Combine(directory, "test_demo.cs"), "");
    File.WriteAllText(Path.Combine(directory, "infra", "main.bicep"), "");
    try
    {
        AgentEvaluationDeployLab.ValidateInputs(directory);
        throw new Exception("The subscription wrapper must not satisfy the resource template requirement.");
    }
    catch (FileNotFoundException error) when (error.Message.Contains("infra/resources.bicep", StringComparison.Ordinal))
    {
    }

    File.WriteAllText(Path.Combine(directory, "infra", "resources.bicep"), "");
    AgentEvaluationDeployLab.ValidateInputs(directory);
    Console.WriteLine("PASS: agent-evaluation deployment input checks");
}
finally
{
    Directory.Delete(directory, recursive: true);
}
