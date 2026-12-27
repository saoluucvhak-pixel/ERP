using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace Hak.Integration.Tests;

/// <summary>Đổi nơi lưu dữ liệu ở màn Quản trị: chọn, chuyển, mở lại phần mềm trên dữ liệu mới. Luôn bắt đầu từ SQLite; có HAK_TEST_PG thì đi trọn hai chiều.</summary>
public sealed class DatabaseSwitchTests : IDisposable
{
    private const string Pw = "Mat-khau-quan-tri-1";
    private readonly string root = Directory.CreateDirectory(Path.Combine(TestHost.Root, $"switch-{Guid.NewGuid():N}")).FullName;
    public void Dispose() { SqliteConnection.ClearAllPools(); Directory.Delete(root, true); }

    private WebApplicationFactory<Program> Host(params (string Key, string Value)[] more) => new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
    {
        b.UseSetting("Hak:Environment", "Test"); b.UseSetting("Hak:LoginRateLimitPerMinute", "0"); b.UseSetting("Hak:DataRoot", root);
        b.UseSetting("Hak:SecretKey", Convert.ToBase64String(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray()));
        foreach (var (k, v) in more) b.UseSetting(k, v);
    });

    private static async Task<(HttpStatusCode Code, JsonNode? Body)> Send(Task<HttpResponseMessage> call) { var r = await call; var t = await r.Content.ReadAsStringAsync(); return (r.StatusCode, t.Length == 0 ? null : JsonNode.Parse(t)); }
    private static async Task<HttpClient> LoginAsync(WebApplicationFactory<Program> f, string user, string password)
    {
        var (code, body) = await Send(f.CreateClient().PostAsJsonAsync("/api/auth/login", new { userName = user, password }));
        Assert.Equal(HttpStatusCode.OK, code);
        var c = f.CreateClient(); c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (string)body!["token"]!); return c;
    }
    private static async Task<HttpClient> FreshAsync(WebApplicationFactory<Program> f)
    {
        Assert.Equal(HttpStatusCode.OK, (await Send(f.CreateClient().PostAsJsonAsync("/api/setup/bootstrap", new { userName = "admin", fullName = "Quản trị", password = Pw }))).Code);
        return await LoginAsync(f, "admin", Pw);
    }

    [Fact]
    public async Task OnlyASystemAdmin_AndNothingChangesWhenTheServerCannotBeReached()
    {
        await using var f = Host();
        var admin = await FreshAsync(f);
        var (_, info) = await Send(admin.GetAsync("/api/admin/database"));
        Assert.Equal(("SQLite", false, null), ((string)info!["kind"]!, (bool)info["byConfiguration"]!, (string?)info["blocker"]));
        Assert.Contains(root, (string)info["where"]!);

        await Send(admin.PostAsJsonAsync("/api/admin/users", new { userName = "kt", fullName = "Kế toán", password = "Mat-khau-tam-12" }));
        var first = await LoginAsync(f, "kt", "Mat-khau-tam-12");
        await Send(first.PostAsJsonAsync("/api/me/password", new { currentPassword = "Mat-khau-tam-12", newPassword = "Mat-khau-rieng-12" }));
        var clerk = await LoginAsync(f, "kt", "Mat-khau-rieng-12");
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(clerk.GetAsync("/api/admin/database"))).Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(clerk.PostAsJsonAsync("/api/admin/database/move", new { target = "PostgreSQL" }))).Code);

        var nowhere = new { host = "127.0.0.1", port = 1, database = "hak", userName = "x", password = "Bi-mat-khong-lo" };
        var (code, error) = await Send(admin.PostAsJsonAsync("/api/admin/database/move", new { target = "PostgreSQL", postgres = nowhere }));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, code);
        Assert.Contains("Không kết nối được", (string)error!["message"]!); Assert.DoesNotContain("Bi-mat", error.ToJsonString());
        Assert.False(File.Exists(Path.Combine(root, "Test", "database.json")));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Send(admin.PostAsJsonAsync("/api/admin/database/move", new { target = "SQLite" }))).Code);
        Assert.Equal(HttpStatusCode.OK, (await Send(admin.PostAsJsonAsync("/api/admin/users", new { userName = "kt2", fullName = "Vẫn ghi được", password = "Mat-khau-tam-12" }))).Code);
    }

    [Fact]
    public async Task DeclaredInServerConfiguration_IsShownButNotChangeable()
    {
        await using var f = Host(("Hak:DatabasePath", Path.Combine(root, "rieng.db")));
        var admin = await FreshAsync(f);
        var (_, info) = await Send(admin.GetAsync("/api/admin/database"));
        Assert.True((bool)info!["byConfiguration"]!); Assert.NotNull(info["blocker"]);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Send(admin.PostAsJsonAsync("/api/admin/database/move", new { target = "PostgreSQL" }))).Code);
    }

    [Fact]
    public async Task Attachments_MoveToASharedFolder_CheckedAndKeptAtTheOldPlace()
    {
        var old = Path.Combine(root, "Test", "attachments"); var shared = Directory.CreateDirectory(Path.Combine(root, "chung")).FullName;
        Directory.CreateDirectory(Path.Combine(old, "ct")); await File.WriteAllTextAsync(Path.Combine(old, "ct", "a.jpg"), "ảnh");
        await using (var f = Host())
        {
            var admin = await FreshAsync(f);
            foreach (var bad in new[] { "tuong-doi", Path.Combine(root, "khong-co"), old, Path.Combine(root, "Test") })
                Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Send(admin.PostAsJsonAsync("/api/admin/database/attachments", new { path = bad }))).Code);
            var (code, done) = await Send(admin.PostAsJsonAsync("/api/admin/database/attachments", new { path = shared }));
            Assert.True(code == HttpStatusCode.OK, done?.ToJsonString()); Assert.Equal(1, (int)done!["files"]!);
        }
        Assert.Equal("ảnh", await File.ReadAllTextAsync(Path.Combine(shared, "ct", "a.jpg"))); Assert.True(File.Exists(Path.Combine(old, "ct", "a.jpg")));
        await using var again = Host();
        var (_, info) = await Send((await LoginAsync(again, "admin", Pw)).GetAsync("/api/admin/database"));
        Assert.Equal((shared, "SQLite"), ((string)info!["attachments"]!, (string)info["kind"]!));   // dữ liệu vẫn là tệp cũ
    }

    /// <summary>Máy một chuyển sang PostgreSQL; máy hai vừa cài nối vào bằng khóa của máy một.</summary>
    [Fact]
    public async Task SecondMachine_ConnectsToTheSharedData_OnlyWithTheRightKey()
    {
        if (TestHost.PostgresServer is null) return;
        using var pg = ScratchPostgresDatabase.Create();
        var cs = new Npgsql.NpgsqlConnectionStringBuilder(pg.ConnectionString);
        var server = new { host = cs.Host, port = cs.Port, database = cs.Database, userName = cs.Username, password = cs.Password };
        string Dir(string name) => Path.Combine(root, name);
        WebApplicationFactory<Program> Machine(string name, string ip = "127.0.0.1") => new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("Hak:Environment", "Development"); b.UseSetting("Hak:LoginRateLimitPerMinute", "0"); b.UseSetting("Hak:DataRoot", Dir(name));   // Development: khóa chủ nằm ở tệp như bản thật
            b.ConfigureServices(s => s.AddSingleton<IStartupFilter>(new FromIp(ip)));
        });
        string Key(string name) => Path.Combine(Dir(name), "Development", "secret.key");

        await using (var one = Machine("mot"))
        {
            var admin = await FreshAsync(one);
            Assert.Equal(HttpStatusCode.OK, (await Send(admin.PostAsJsonAsync("/api/admin/database/move", new { target = "PostgreSQL", postgres = server }))).Code);
        }
        var key = await File.ReadAllTextAsync(Key("mot"));
        await using (var far = Machine("xa", "192.168.1.9"))
            Assert.Equal(HttpStatusCode.Unauthorized, (await Send(far.CreateClient().PostAsJsonAsync("/api/setup/connect", new { postgres = server, secretKey = key }))).Code);
        await using (var two = Machine("hai"))
        {
            var anon = two.CreateClient();
            Assert.True((bool)(await Send(anon.GetAsync("/api/setup/status"))).Body!["canConnect"]!);
            var own = await File.ReadAllTextAsync(Key("hai"));
            foreach (var (bad, why) in new[] { ("abc", "secret.key"), (own, "Khóa không khớp") })
            {
                var (code, body) = await Send(anon.PostAsJsonAsync("/api/setup/connect", new { postgres = server, secretKey = bad }));
                Assert.Equal(HttpStatusCode.UnprocessableEntity, code); Assert.Contains(why, (string)body!["message"]!);
            }
            Assert.Equal(own, await File.ReadAllTextAsync(Key("hai")));
            var (ok, done) = await Send(anon.PostAsJsonAsync("/api/setup/connect", new { postgres = server, secretKey = key }));
            Assert.True(ok == HttpStatusCode.OK, done?.ToJsonString());
        }
        await using (var two = Machine("hai"))
        {
            var admin = await LoginAsync(two, "admin", Pw);
            Assert.Equal("PostgreSQL", (string)(await Send(admin.GetAsync("/api/admin/database"))).Body!["kind"]!);
        }
        await using (var three = Machine("ba"))   // đã có dữ liệu riêng thì không nối đè
        {
            await FreshAsync(three);
            Assert.Equal(HttpStatusCode.Forbidden, (await Send(three.CreateClient().PostAsJsonAsync("/api/setup/connect", new { postgres = server, secretKey = key }))).Code);
        }
    }

    private sealed class FromIp(string ip) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app => { app.Use((http, go) => { http.Connection.RemoteIpAddress = IPAddress.Parse(ip); return go(); }); next(app); };
    }

    [Fact]
    public async Task SwitchToPostgres_ReopenThere_SwitchBack_WithTheSameUsers()
    {
        if (TestHost.PostgresServer is null) return;   // chiều đi cần máy chủ PostgreSQL thật
        using var pg = ScratchPostgresDatabase.Create();
        var cs = new Npgsql.NpgsqlConnectionStringBuilder(pg.ConnectionString);
        var settings = Path.Combine(root, "Test", "database.json");
        var server = new { host = cs.Host, port = cs.Port, database = cs.Database, userName = cs.Username, password = cs.Password };
        await using (var f = Host())
        {
            var admin = await FreshAsync(f);
            var (_, check) = await Send(admin.PostAsJsonAsync("/api/admin/database/check", server));
            Assert.True((bool)check!["empty"]!);
            var (code, moved) = await Send(admin.PostAsJsonAsync("/api/admin/database/move", new { target = "PostgreSQL", postgres = server }));
            Assert.True(code == HttpStatusCode.OK, moved?.ToJsonString());
            Assert.True((long)moved!["rows"]! > 0);
            Assert.DoesNotContain($"\"{cs.Password}\"", await File.ReadAllTextAsync(settings));
            var (after, why) = await Send(admin.GetAsync("/api/me"));   // không ai làm tiếp trên dữ liệu cũ
            Assert.Equal(HttpStatusCode.UnprocessableEntity, after); Assert.Contains("mở lại phần mềm", (string)why!["message"]!);
        }
        await using (var f = Host())
        {
            var admin = await LoginAsync(f, "admin", Pw);
            var (_, info) = await Send(admin.GetAsync("/api/admin/database"));
            Assert.Equal("PostgreSQL", (string)info!["kind"]!); Assert.DoesNotContain("assword", (string)info["where"]!);
            Assert.Equal(HttpStatusCode.OK, (await Send(admin.PostAsJsonAsync("/api/admin/users", new { userName = "them", fullName = "Thêm ở PostgreSQL", password = "Mat-khau-tam-12" }))).Code);
            Assert.False((bool)(await Send(admin.PostAsJsonAsync("/api/admin/database/check", server))).Body!["empty"]!);
            Assert.Equal(HttpStatusCode.OK, (await Send(admin.PostAsJsonAsync("/api/admin/database/move", new { target = "SQLite" }))).Code);
        }
        await using (var f = Host())
        {
            var admin = await LoginAsync(f, "admin", Pw);
            var (_, info) = await Send(admin.GetAsync("/api/admin/database"));
            Assert.Equal("SQLite", (string)info!["kind"]!); Assert.False(((string)info["where"]!).EndsWith("hak.db", StringComparison.Ordinal));
            await LoginAsync(f, "them", "Mat-khau-tam-12");
        }
        Assert.DoesNotContain(root, await File.ReadAllTextAsync(settings));   // chép thư mục dữ liệu sang ổ khác vẫn mở đúng tệp
        Assert.True(File.Exists(Path.Combine(root, "Test", "hak.db")));   // dữ liệu cũ không bị xóa
    }
}
