using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Npgsql;

namespace Hak.Integration.Tests;

/// <summary>Đổi mật khẩu, địa chỉ của PostgreSQL đang dùng (Quản trị → Nơi lưu dữ liệu). Phần từ chối chạy với SQLite; phần đổi thật cần HAK_TEST_PG.</summary>
public sealed class DatabaseConnectionTests : IDisposable
{
    private const string Pw = "Mat-khau-quan-tri-1", First = "Mat-khau-csdl-DAU", Second = "Mat-khau-csdl-SAU";
    private static readonly string Key = Convert.ToBase64String(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray());
    private readonly string root = Directory.CreateDirectory(Path.Combine(TestHost.Root, $"connection-{Guid.NewGuid():N}")).FullName;
    private readonly List<string> cleanup = [];

    public void Dispose()
    {
        SqliteConnection.ClearAllPools(); NpgsqlConnection.ClearAllPools();
        foreach (var sql in Enumerable.Reverse(cleanup)) try { Admin(sql); } catch (NpgsqlException) { /* máy chủ thử đã tắt */ }
        Directory.Delete(root, true);
    }

    private WebApplicationFactory<Program> Host(string name = "may", string? key = null, params (string Key, string Value)[] more) => new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
    {
        b.UseSetting("Hak:Environment", "Test"); b.UseSetting("Hak:LoginRateLimitPerMinute", "0"); b.UseSetting("Hak:DataRoot", Path.Combine(root, name)); b.UseSetting("Hak:SecretKey", key ?? Key);
        foreach (var (k, v) in more) b.UseSetting(k, v);
    });
    private string Saved(string name = "may") => File.ReadAllText(Path.Combine(root, name, "Test", "database.json"));

    private static async Task<(HttpStatusCode Code, JsonNode? Body)> Send(Task<HttpResponseMessage> call) { var r = await call; var t = await r.Content.ReadAsStringAsync(); return (r.StatusCode, t.Length == 0 ? null : JsonNode.Parse(t)); }
    private static async Task<HttpClient> LoginAsync(WebApplicationFactory<Program> f, string user, string password)
    {
        var (code, body) = await Send(f.CreateClient().PostAsJsonAsync("/api/auth/login", new { userName = user, password }));
        Assert.True(code == HttpStatusCode.OK, body?.ToJsonString());
        var c = f.CreateClient(); c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (string)body!["token"]!); return c;
    }
    private static async Task<HttpClient> FreshAsync(WebApplicationFactory<Program> f)
    {
        Assert.Equal(HttpStatusCode.OK, (await Send(f.CreateClient().PostAsJsonAsync("/api/setup/bootstrap", new { userName = "admin", fullName = "Quản trị", password = Pw }))).Code);
        return await LoginAsync(f, "admin", Pw);
    }
    private static async Task<HttpClient> ClerkAsync(WebApplicationFactory<Program> f, HttpClient admin)
    {
        await Send(admin.PostAsJsonAsync("/api/admin/users", new { userName = "kt", fullName = "Kế toán", password = "Mat-khau-tam-12" }));
        await Send((await LoginAsync(f, "kt", "Mat-khau-tam-12")).PostAsJsonAsync("/api/me/password", new { currentPassword = "Mat-khau-tam-12", newPassword = "Mat-khau-rieng-12" }));
        return await LoginAsync(f, "kt", "Mat-khau-rieng-12");
    }

    private static NpgsqlConnection Connect(string database) { var c = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(TestHost.PostgresServer) { Database = database, Pooling = false }.ConnectionString); c.Open(); return c; }
    private static void Admin(string sql, string database = "postgres") { using var c = Connect(database); using var q = new NpgsqlCommand(sql, c); q.ExecuteNonQuery(); }
    private string Database(string? template = null)
    {
        var name = $"hak_test_{Guid.NewGuid():N}";
        Admin($"CREATE DATABASE \"{name}\"" + (template is null ? " ENCODING 'UTF8'" : $" TEMPLATE \"{template}\""));
        cleanup.Add($"DROP DATABASE IF EXISTS \"{name}\" WITH (FORCE)");
        return name;
    }
    private string Role(string password)
    {
        var name = $"hak_test_role_{Guid.NewGuid():N}"[..40];
        Admin($"CREATE ROLE \"{name}\" LOGIN SUPERUSER PASSWORD '{password}'");   // superuser: test chép cơ sở dữ liệu làm mẫu, không phải khuyến nghị cho bản thật
        cleanup.Add($"DROP ROLE IF EXISTS \"{name}\"");
        return name;
    }
    private static object Server(string database, string user, string? password)
    {
        var s = new NpgsqlConnectionStringBuilder(TestHost.PostgresServer);
        return new { host = s.Host, port = s.Port, database, userName = user, password };
    }
    private async Task MoveAsync(string name, object server, string? key = null)
    {
        await using var f = Host(name, key);
        var (code, body) = await Send((await FreshAsync(f)).PostAsJsonAsync("/api/admin/database/move", new { target = "PostgreSQL", postgres = server }));
        Assert.True(code == HttpStatusCode.OK, body?.ToJsonString());
    }

    /// <summary>Để trống mật khẩu chỉ giữ mật khẩu đang lưu khi cách mã hóa đường truyền không yếu hơn bản đang lưu (Prefer &lt; Require &lt; VerifyFull).</summary>
    [Fact]
    public void SavedPassword_IsNotReusedWhenTheSslModeGetsWeaker()
    {
        var key = new Hak.Application.Security.MasterKey(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray());
        Hak.Api.DatabaseSettings At(string ssl) => new("PostgreSQL", Host: "db.lan", Port: 5432, Database: "hak", UserName: "hak_app", SslMode: ssl);
        var saved = At("Require") with { ProtectedPassword = key.Protect(First) };
        Assert.Equal(First, Hak.Api.DatabaseConnection.PasswordFor(At("Require"), null, saved, key));
        Assert.Equal(First, Hak.Api.DatabaseConnection.PasswordFor(At("VerifyFull"), "", saved, key));
        var weaker = Assert.Throws<Hak.Domain.Common.DomainException>(() => Hak.Api.DatabaseConnection.PasswordFor(At("Prefer"), null, saved, key));
        Assert.Contains("nhập lại mật khẩu", weaker.Message);
        Assert.Equal(Second, Hak.Api.DatabaseConnection.PasswordFor(At("Prefer"), Second, saved, key));   // nhập lại thì hạ được
        var strict = saved with { SslMode = "VerifyFull" };
        Assert.Throws<Hak.Domain.Common.DomainException>(() => Hak.Api.DatabaseConnection.PasswordFor(At("Require"), null, strict, key));
    }

    [Fact]
    public async Task OnSqlite_OrDeclaredInConfiguration_OrByAnotherUser_NothingCanBeChanged()
    {
        var target = new { postgres = new { host = "127.0.0.1", port = 1, database = "hak", userName = "x", password = "Bi-mat-khong-lo" } };
        await using (var f = Host())
        {
            var admin = await FreshAsync(f);
            var clerk = await ClerkAsync(f, admin);
            foreach (var path in new[] { "/api/admin/database/connection", "/api/admin/database/connection/check" })
            {
                Assert.Equal(HttpStatusCode.Unauthorized, (await Send(f.CreateClient().PostAsJsonAsync(path, target))).Code);
                Assert.Equal(HttpStatusCode.Forbidden, (await Send(clerk.PostAsJsonAsync(path, target))).Code);
                var (code, error) = await Send(admin.PostAsJsonAsync(path, target));
                Assert.Equal(HttpStatusCode.UnprocessableEntity, code); Assert.Contains("SQLite", (string)error!["message"]!);
            }
            Assert.Null((await Send(admin.GetAsync("/api/admin/database"))).Body!["connection"]);
        }
        await using (var f = Host("khai", null, ("Hak:DatabasePath", Path.Combine(root, "khai.db"))))
        {
            var (code, error) = await Send((await FreshAsync(f)).PostAsJsonAsync("/api/admin/database/connection", target));
            Assert.Equal(HttpStatusCode.UnprocessableEntity, code); Assert.Contains("khai bằng cấu hình", (string)error!["message"]!);
        }
        Assert.False(File.Exists(Path.Combine(root, "may", "Test", "database.json")));
    }

    [Fact]
    public async Task PasswordChangedOnTheServer_SavedHere_WorksAfterReopening_AndNeverAppearsAnywhere()
    {
        if (TestHost.PostgresServer is null) return;
        var (database, role) = (Database(), Role(First));
        await MoveAsync("may", Server(database, role, First));
        await using (var f = Host())
        {
            var admin = await LoginAsync(f, "admin", Pw);
            var clerk = await ClerkAsync(f, admin);
            var (_, info) = await Send(admin.GetAsync("/api/admin/database"));
            Assert.Equal((database, role, true), ((string)info!["connection"]!["database"]!, (string)info["connection"]!["userName"]!, (bool)info["connection"]!["hasPassword"]!));
            Assert.DoesNotContain(First, info.ToJsonString()); Assert.DoesNotContain("enc1:", info.ToJsonString());

            Admin($"ALTER ROLE \"{role}\" PASSWORD '{Second}'");
            var before = Saved();
            foreach (var wrong in new[] { First, "Sai-hoan-toan" })
            {
                var (code, error) = await Send(admin.PostAsJsonAsync("/api/admin/database/connection", new { postgres = Server(database, role, wrong) }));
                Assert.Equal(HttpStatusCode.UnprocessableEntity, code); Assert.Contains("sai tài khoản hoặc mật khẩu", (string)error!["message"]!);
                Assert.DoesNotContain(wrong, error.ToJsonString());
            }
            Assert.Equal(HttpStatusCode.Forbidden, (await Send(clerk.PostAsJsonAsync("/api/admin/database/connection", new { postgres = Server(database, role, Second) }))).Code);
            Assert.Equal(before, Saved());

            var (ok, check) = await Send(admin.PostAsJsonAsync("/api/admin/database/connection/check", new { postgres = Server(database, role, Second) }));
            Assert.True(ok == HttpStatusCode.OK, check?.ToJsonString()); Assert.False((bool)check!["older"]!);
            Assert.Equal(before, Saved());   // thử thì chưa đổi gì
            var (saved, done) = await Send(admin.PostAsJsonAsync("/api/admin/database/connection", new { postgres = Server(database, role, Second) }));
            Assert.True(saved == HttpStatusCode.OK, done?.ToJsonString());
            Assert.False((bool)done!["restarts"]!);
            Assert.DoesNotContain(Second, done.ToJsonString());
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Send(admin.GetAsync("/api/me"))).Code);   // phải mở lại phần mềm
        }
        Assert.DoesNotContain(Second, Saved()); Assert.Contains("enc1:", Saved());
        NpgsqlConnection.ClearAllPools();   // không để kết nối mở từ trước che lỗi mật khẩu
        await using (var f = Host())
        {
            var admin = await LoginAsync(f, "admin", Pw);
            var (same, why) = await Send(admin.PostAsJsonAsync("/api/admin/database/connection", new { postgres = Server(database, role, Second) }));
            Assert.Equal(HttpStatusCode.UnprocessableEntity, same); Assert.Contains("trùng với kết nối", (string)why!["message"]!);
        }
        using var c = Connect(database);
        using var q = new NpgsqlCommand("SELECT data_json, (SELECT string_agg(coalesce(data_json, ''), ' ') FROM audit_logs), user_id IS NOT NULL FROM audit_logs WHERE action = 'database.connection'", c);
        using var r = q.ExecuteReader();
        Assert.True(r.Read());
        var entry = JsonNode.Parse(r.GetString(0))!;
        Assert.True((bool)entry["passwordChanged"]!); Assert.Equal(role, (string)entry["to"]!["UserName"]!); Assert.True(r.GetBoolean(2));
        foreach (var secret in new[] { First, Second, "Sai-hoan-toan", "enc1:" }) Assert.DoesNotContain(secret, r.GetString(1));
        Assert.False(r.Read());   // lần bị từ chối không ghi là đã đổi
    }

    [Fact]
    public async Task OnlyTheDataInUse_IsAccepted()
    {
        if (TestHost.PostgresServer is null) return;
        var role = Role(First);
        var (mine, empty, foreign, sameKey, otherKey) = (Database(), Database(), Database(), Database(), Database());
        Admin("CREATE TABLE hoa_don (id int)", foreign);
        await MoveAsync("may", Server(mine, role, First));
        await MoveAsync("cty-khac", Server(sameKey, role, First));   // cài đặt khác nhưng dùng lại cùng khóa chủ
        await MoveAsync("khoa-khac", Server(otherKey, role, First), Convert.ToBase64String(Enumerable.Range(60, 32).Select(i => (byte)i).ToArray()));
        var before = Saved();
        await using var f = Host();
        var admin = await LoginAsync(f, "admin", Pw);
        foreach (var (database, why) in new[] { (empty, "chưa có dữ liệu"), (foreign, "chưa có dữ liệu"), ("hak_test_khong_co", "chưa có dữ liệu"), (sameKey, "không phải của bản cài này"), (otherKey, "không phải của bản cài này") })
        {
            var (code, error) = await Send(admin.PostAsJsonAsync("/api/admin/database/connection", new { postgres = Server(database, role, First), acceptOlder = true }));
            Assert.Equal(HttpStatusCode.UnprocessableEntity, code); Assert.Contains(why, (string)error!["message"]!);
        }
        // Mật khẩu đang lưu không được gửi tới máy chủ hay tài khoản khác.
        var (moved, ask) = await Send(admin.PostAsJsonAsync("/api/admin/database/connection/check", new { postgres = new { host = "127.0.0.9", port = 5432, database = mine, userName = role } }));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, moved); Assert.Contains("phải nhập mật khẩu", (string)ask!["message"]!);
        Assert.Equal(before, Saved());
        Assert.Equal(HttpStatusCode.OK, (await Send(admin.GetAsync("/api/me"))).Code);   // bị từ chối thì vẫn làm việc bình thường
    }

    [Fact]
    public async Task RestoredCopy_NeedsAnExplicitYes_AndIsRecordedOnBothSides()
    {
        if (TestHost.PostgresServer is null) return;
        var role = Role(First);
        var live = Database();
        await MoveAsync("may", Server(live, role, First));
        NpgsqlConnection.ClearAllPools();
        var restored = Database(template: live);
        await using (var f = Host())
        {
            var admin = await LoginAsync(f, "admin", Pw);
            await Send(admin.PostAsJsonAsync("/api/admin/users", new { userName = "sau", fullName = "Nhập sau khi sao lưu", password = "Mat-khau-tam-12" }));
            var target = Server(restored, role, null);   // cùng máy chủ, cùng tài khoản: giữ mật khẩu đang lưu
            Assert.True((bool)(await Send(admin.PostAsJsonAsync("/api/admin/database/connection/check", new { postgres = target }))).Body!["older"]!);
            var (code, error) = await Send(admin.PostAsJsonAsync("/api/admin/database/connection", new { postgres = target }));
            Assert.Equal(HttpStatusCode.UnprocessableEntity, code); Assert.Contains("bản cũ hơn", (string)error!["message"]!);
            var (ok, done) = await Send(admin.PostAsJsonAsync("/api/admin/database/connection", new { postgres = target, acceptOlder = true }));
            Assert.True(ok == HttpStatusCode.OK, done?.ToJsonString());
        }
        foreach (var database in new[] { live, restored })
        {
            using var c = Connect(database); using var q = new NpgsqlCommand("SELECT count(*) FROM audit_logs WHERE action = 'database.connection'", c);
            Assert.Equal(1L, q.ExecuteScalar());
        }
        await using var again = Host();
        var (_, info) = await Send((await LoginAsync(again, "admin", Pw)).GetAsync("/api/admin/database"));
        Assert.Contains(restored, (string)info!["where"]!);
        Assert.Null((await Send(again.CreateClient().PostAsJsonAsync("/api/auth/login", new { userName = "sau", password = "Mat-khau-tam-12" }))).Body?["token"]);
    }

    /// <summary>Đổi mật khẩu trên máy chủ rồi mới nhớ tới phần mềm: không mở được nữa, sửa bằng lệnh tại máy.</summary>
    [Fact]
    public async Task WhenItNoLongerOpens_TheLocalCommandRepairsIt()
    {
        if (TestHost.PostgresServer is null) return;
        var (database, role) = (Database(), Role(First));
        await MoveAsync("may", Server(database, role, First));
        Admin($"ALTER ROLE \"{role}\" PASSWORD '{Second}'"); NpgsqlConnection.ClearAllPools();
        var (code, output) = await RunAsync("");
        Assert.NotEqual(0, code); Assert.Contains("Doi ket noi PostgreSQL.cmd", output); Assert.DoesNotContain(First, output);

        var before = Saved();
        (code, output) = await RunAsync("\n\n\n\nSai-mat-khau\n", "--database-connection");
        Assert.Equal(1, code); Assert.Contains("Không đổi gì", output); Assert.DoesNotContain("Sai-mat-khau", output);
        (code, output) = await RunAsync($"\n\n\n\n{Second}\nK\n", "--database-connection");
        Assert.Equal(1, code); Assert.Equal(before, Saved());
        (code, output) = await RunAsync($"\n\n\n\n{Second}\nC\n", "--database-connection");
        Assert.True(code == 0, output); Assert.DoesNotContain(Second, output + Saved());
        await using var f = Host();
        await LoginAsync(f, "admin", Pw);
    }

    private async Task<(int Code, string Output)> RunAsync(string input, params string[] command)
    {
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, WorkingDirectory = AppContext.BaseDirectory };
        foreach (var a in new[] { Path.Combine(AppContext.BaseDirectory, "Hak.Api.dll"), "--Hak:Environment=Test", $"--Hak:DataRoot={Path.Combine(root, "may")}", $"--Hak:SecretKey={Key}", "--urls=http://127.0.0.1:0" }.Concat(command)) start.ArgumentList.Add(a);
        using var p = Process.Start(start)!;
        var (o, e) = (p.StandardOutput.ReadToEndAsync(), p.StandardError.ReadToEndAsync());
        await p.StandardInput.WriteAsync(input); p.StandardInput.Close();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await p.WaitForExitAsync(limit.Token);
        return (p.ExitCode, await o + await e);
    }
}
