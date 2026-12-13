#:include deploy_lab.cs

var directory = Path.Combine(Path.GetTempPath(), "entra-agent-id-test-" + Guid.NewGuid().ToString("N"));
try
{
    Directory.CreateDirectory(Path.Combine(directory, "infra"));
    File.WriteAllText(Path.Combine(directory, "infra", "main.bicep"), "");
    File.WriteAllText(Path.Combine(directory, "test_demo.cs"), "");
    File.WriteAllText(Path.Combine(directory, "demo.cs"), "");

    var missingResourceTemplate = false;
    try { EntraAgentDeployLab.ValidateInputs(directory); }
    catch (FileNotFoundException) { missingResourceTemplate = true; }
    if (!missingResourceTemplate)
        throw new Exception("The resource-group template must be required even when the azd wrapper exists.");

    File.Delete(Path.Combine(directory, "infra", "main.bicep"));
    File.WriteAllText(Path.Combine(directory, "infra", "resources.bicep"), "");
    EntraAgentDeployLab.ValidateInputs(directory);
}
finally
{
    Directory.Delete(directory, recursive: true);
}

Console.WriteLine("PASS: entra-agent-id deployment input regression checks");
