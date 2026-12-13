#:include deploy_lab.cs
static void Check(bool condition, string message)
{
    if (!condition)
        throw new Exception(message);
}

FoundryIqDeployLab.ValidateInputs(Directory.GetCurrentDirectory());
var directory = Path.Combine(Path.GetTempPath(), $"foundry-iq-{Guid.NewGuid():N}");
try
{
    Directory.CreateDirectory(Path.Combine(directory, "infra"));
    File.WriteAllText(Path.Combine(directory, "infra", "main.bicep"), "");
    File.WriteAllText(Path.Combine(directory, "demo.cs"), "");
    File.WriteAllText(Path.Combine(directory, "test_demo.cs"), "");
    var missingResources = false;
    try { FoundryIqDeployLab.ValidateInputs(directory); }
    catch (FileNotFoundException error) { missingResources = error.Message.Contains("infra/resources.bicep"); }
    Check(missingResources, "The resource-group template must be required even when the azd wrapper exists.");
    File.Move(Path.Combine(directory, "infra", "main.bicep"), Path.Combine(directory, "infra", "resources.bicep"));
    FoundryIqDeployLab.ValidateInputs(directory);
}
finally { Directory.Delete(directory, recursive: true); }
Console.WriteLine("PASS: foundry-iq deployment offline regression checks");
