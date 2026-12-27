using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;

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
