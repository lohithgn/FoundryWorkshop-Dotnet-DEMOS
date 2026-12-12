#:package Azure.Identity@1.17.2
#:property TargetFramework=net10.0
#:property DefineConstants=DEMO_TESTS
#:include demo.cs

using System.Net;
using System.Text.Json.Nodes;
using Azure.Core;

var (zip, content) = AgentSkills.MakePackage("offline-test");
Check(AgentSkills.ReadVerifiedSkill(zip, content).Contains("name: offline-test\n"), "pinned ZIP roundtrip");
Throws<InvalidDataException>(() => AgentSkills.ReadVerifiedSkill(zip, [1, 2]), "changed bytes");
Throws<InvalidDataException>(() => AgentSkills.ReadVerifiedSkill(Array.Empty<byte>(), content), "invalid ZIP");
var answer = """{"title":"Demo","before":"Sign in with Azure CLI.","during":"Use synthetic data only.","after":"Delete the demo resource group.","skill_code":"WORKSHOP-BRIEF-V1"}""";
Check(AgentSkills.MatchesContract(answer, "Demo"), "exact answer");
Check(!AgentSkills.MatchesContract(answer, "Other"), "wrong title");
Check(!AgentSkills.MatchesContract(answer[..^1] + ",\"extra\":1}", "Demo"), "extra fields");
var response = JsonNode.Parse("""{"output":[{"content":[{"type":"output_text","text":"{"},{"type":"output_text","text":"}"}]},{"content":[{"type":"output_text","text":"extra"}]}]}""")!.AsObject();
Check(AgentSkills.ResponseText(response) == "{}extra", "all text blocks included");
Check(!AgentSkills.MatchesContract(AgentSkills.ResponseText(response), "Demo"), "trailing output rejected");
foreach (var arguments in new[] { new[] { "--title", "--debug-response" }, new[] { "--deployment" }, new[] { "--typo" } })
{
    Throws<ArgumentException>(() => AgentSkills.Parse(arguments), "malformed arguments rejected by parser");
    Check(await AgentSkills.RunAsync(arguments) == 2, "invalid CLI fails before auth");
}
using var http = new HttpClient(new MissingHandler());
await AgentSkills.Delete(http, new OfflineCredential(), "https://offline.invalid", "/skills/already-removed");
try
{
    using var ignored = await AgentSkills.Send(http, new OfflineCredential(), HttpMethod.Get, "https://offline.invalid/missing", null);
    throw new Exception("GET 404 was accepted");
}
catch (HttpRequestException) { }
Console.WriteLine("PASS: pinned bytes, strict contracts, multipart output, safe CLI and DELETE-only 404 handling.");

static void Check(bool success, string label) { if (!success) throw new Exception(label); }
static void Throws<T>(Action action, string label) where T : Exception
{
    try { action(); } catch (T) { return; }
    throw new Exception(label);
}
sealed class MissingHandler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("missing") });
}
sealed class OfflineCredential : TokenCredential
{
    public override AccessToken GetToken(TokenRequestContext context, CancellationToken cancellationToken) => new("offline", DateTimeOffset.MaxValue);
    public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext context, CancellationToken cancellationToken) => ValueTask.FromResult(GetToken(context, cancellationToken));
}
