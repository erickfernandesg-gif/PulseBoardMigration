using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace PulseBoardMigration.Tests;

public class AcceptanceLiveUiTests
{
    [AcceptanceLiveFact]
    public async Task AssignmentTestingAndReturnThroughHttp()
    {
        var config = new ConfigurationBuilder().AddUserSecrets("PulseBoardMigration-2e23e986-f52c-4ae3-952e-5236dd83454c").AddEnvironmentVariables().Build();
        using var api = new HttpClient { BaseAddress = new Uri(config["Supabase:Url"]!.TrimEnd('/') + "/") };
        var serviceKey = config["Supabase:ServiceRoleKey"]!;
        api.DefaultRequestHeaders.Add("apikey", serviceKey);
        if (!serviceKey.StartsWith("sb_secret_", StringComparison.Ordinal)) api.DefaultRequestHeaders.Authorization = new("Bearer",serviceKey);
        using var dev = NewWeb(); using var tester = NewWeb(); using var outsider = NewWeb();
        var ids = new List<Guid>(); Guid? boardId=null; var suffix=Guid.NewGuid().ToString("N");
        var password=Guid.NewGuid().ToString("N")+"aA!9";
        try
        {
            var devId=await CreateUser("dev"); var testerId=await CreateUser("tester"); var outsiderId=await CreateUser("outsider");
            await Expect(await api.PatchAsJsonAsync($"rest/v1/profiles?id=eq.{devId}",new {role="admin"}),HttpStatusCode.NoContent);
            await Login(dev,"dev"); await Login(tester,"tester"); await Login(outsider,"outsider");
            var token=await Token(dev,"/Boards");
            var name="AUDIT-ACCEPTANCE-"+suffix;
            await Expect(await Post(dev,"/Boards/Create",token,("name",name),("operationProfile","delivery")),HttpStatusCode.Redirect);
            var boards=await Read(await api.GetAsync($"rest/v1/boards?owner_id=eq.{devId}&select=id,name"));
            boardId=boards.EnumerateArray().Single(x=>x.GetProperty("name").GetString()==name).GetProperty("id").GetGuid();
            token=await Token(dev,$"/Boards/Details/{boardId}");
            var create=await Post(dev,"/Boards/CreateTask",token,("boardId",boardId.ToString()!),("title","AUDIT fluxo de testes"),("columnId","todo"),("priority","medium"),("assignedTo",devId.ToString()));
            await Expect(create,HttpStatusCode.OK); Assert.True((await Read(create)).GetProperty("success").GetBoolean());
            var tasks=await Read(await api.GetAsync($"rest/v1/tasks?board_id=eq.{boardId}&select=id,status,assigned_to,custom_fields"));
            var task=tasks[0].GetProperty("id").GetGuid();
            var noAccess=await outsider.GetAsync($"/Boards/Details/{boardId}"); Assert.True(noAccess.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden);
            var send=await Post(dev,"/Work/Handoff",token,("taskId",task.ToString()),("toUserId",testerId.ToString()),("stage","homologation"),("sendForTesting","true"),("notes","Teste fictício"));
            await Expect(send,HttpStatusCode.OK); Assert.True((await Read(send)).GetProperty("success").GetBoolean());
            var testerHtml=await tester.GetStringAsync("/Work"); Assert.Contains("AUDIT fluxo de testes",testerHtml); Assert.Contains("Teste OK e devolver",testerHtml); Assert.DoesNotContain("ACEITAR OU RECUSAR",testerHtml);
            var assignment=await CurrentRound(task); token=TokenFrom(testerHtml);
            var unauthorizedToken=await Token(outsider,"/Work");
            await Expect(await Post(outsider,"/Work/FinishTesting",unauthorizedToken,("taskId",task.ToString()),("assignmentId",assignment.ToString()),("result","approve")),HttpStatusCode.Redirect);
            var afterUnauthorized=await Task(task); Assert.NotEqual("done",afterUnauthorized.GetProperty("status").GetString());
            await Expect(await Post(tester,"/Work/FinishTesting",token,("taskId",task.ToString()),("assignmentId",assignment.ToString()),("result","return"),("note","Correção fictícia")),HttpStatusCode.Redirect);
            var afterReturn=await Task(task); Assert.Equal("todo",afterReturn.GetProperty("status").GetString()); Assert.Equal(devId,afterReturn.GetProperty("assigned_to").GetGuid());
            token=await Token(dev,$"/Boards/Details/{boardId}");
            send=await Post(dev,"/Work/Handoff",token,("taskId",task.ToString()),("toUserId",testerId.ToString()),("stage","homologation"),("sendForTesting","true"));
            await Expect(send,HttpStatusCode.OK); Assert.True((await Read(send)).GetProperty("success").GetBoolean());
            assignment=await CurrentRound(task); token=await Token(tester,"/Work");
            await Expect(await Post(tester,"/Work/FinishTesting",token,("taskId",task.ToString()),("assignmentId",assignment.ToString()),("result","approve")),HttpStatusCode.Redirect);
            var returned=await Task(task); Assert.Equal("todo",returned.GetProperty("status").GetString()); Assert.Equal(devId,returned.GetProperty("assigned_to").GetGuid());
        }
        finally
        {
            if (boardId.HasValue) await Expect(await api.DeleteAsync($"rest/v1/boards?id=eq.{boardId}"),HttpStatusCode.NoContent);
            foreach (var id in ids) await Expect(await api.DeleteAsync($"auth/v1/admin/users/{id}"),HttpStatusCode.OK);
        }
        HttpClient NewWeb()=>new(new HttpClientHandler { AllowAutoRedirect=false,CookieContainer=new CookieContainer() }) {BaseAddress=new Uri(Environment.GetEnvironmentVariable("PULSEBOARD_TEST_URL")??"http://127.0.0.1:5219")};
        async Task<Guid> CreateUser(string label) { using var r=await api.PostAsJsonAsync("auth/v1/admin/users",new {email=$"audit-{label}-{suffix}@example.invalid",password,email_confirm=true,user_metadata=new {full_name="Teste descartável"}}); await Expect(r,HttpStatusCode.OK); var id=(await Read(r)).GetProperty("id").GetGuid();ids.Add(id);return id; }
        async Task Login(HttpClient client,string label) { var t=await Token(client,"/Auth/Login");await Expect(await Post(client,"/Auth/Login",t,("email",$"audit-{label}-{suffix}@example.invalid"),("password",password)),HttpStatusCode.Redirect); }
        async Task<JsonElement> Task(Guid id) { var x=await Read(await api.GetAsync($"rest/v1/tasks?id=eq.{id}&select=id,status,assigned_to,custom_fields"));return x[0]; }
        async Task<Guid> CurrentRound(Guid id) {var t=await Task(id);return t.GetProperty("custom_fields").GetProperty("testing").GetProperty("assignment").GetGuid();}
    }
    private static string TokenFrom(string html)=>WebUtility.HtmlDecode(Regex.Match(html,"name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
    private static async Task<string> Token(HttpClient c,string path) {var html=await c.GetStringAsync(path);var t=TokenFrom(html);Assert.False(string.IsNullOrEmpty(t));return t;}
    private static Task<HttpResponseMessage> Post(HttpClient c,string path,string token,params (string Key,string Value)[] values)=>c.PostAsync(path,new FormUrlEncodedContent(values.Append((Key:"__RequestVerificationToken",Value:token)).Select(v=>new KeyValuePair<string,string>(v.Key,v.Value))));
    private static async Task<JsonElement> Read(HttpResponseMessage response)=>JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
    private static Task Expect(HttpResponseMessage response,HttpStatusCode status){Assert.True(response.StatusCode==status,$"{response.RequestMessage?.RequestUri?.AbsolutePath}: esperado {(int)status}, obtido {(int)response.StatusCode}");return Task.CompletedTask;}
    private sealed class AcceptanceLiveFactAttribute : FactAttribute
    {
        public AcceptanceLiveFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("PULSEBOARD_RUN_ACCEPTANCE_LIVE") != "1")
                Skip = "Integração real exige autorização e aplicação local configurada.";
        }
    }
}
