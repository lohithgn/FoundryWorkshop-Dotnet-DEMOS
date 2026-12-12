using System.Diagnostics;

internal static class PublicationCli
{
    internal static ProcessStartInfo CreateStart(string subscription, params string[] arguments)
    {
        if (!Guid.TryParse(subscription, out _))
            throw new ArgumentException("deployment.json must record a subscription ID; provision this lab again.");
        var values = arguments.Concat(["--subscription", subscription]).ToArray();
        var start = new ProcessStartInfo(OperatingSystem.IsWindows() ? "cmd.exe" : "az")
        {
            UseShellExecute = false
        };
        if (OperatingSystem.IsWindows())
        {
            // Azure CLI is az.cmd on Windows. Expand quoted arguments once, with delayed expansion off.
            var placeholders = new List<string>();
            for (var index = 0; index < values.Length; index++)
            {
                if (values[index].IndexOfAny(['"', '\r', '\n', '\0']) >= 0)
                    throw new ArgumentException("Azure CLI arguments cannot contain quotes, newlines, or NUL.");
                var name = $"FOUNDRY_CLI_ARG_{index}";
                start.Environment[name] = values[index];
                placeholders.Add($"\"%{name}%\"");
            }
            start.Arguments = "/d /v:off /s /c \"az " + string.Join(" ", placeholders) + "\"";
        }
        else
        {
            foreach (var value in values) start.ArgumentList.Add(value);
        }
        return start;
    }
}
