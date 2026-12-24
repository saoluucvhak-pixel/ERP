using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Hak.Integration.Tests;

/// <summary>Tạo người dùng qua API như thật: quản trị đặt mật khẩu tạm, người dùng đăng nhập rồi tự đổi sang mật khẩu dùng trong test.</summary>
internal static class FirstLogin
{
    public static async Task<string> CreateUserAsync(HttpClient admin, HttpClient anon, string userName, string fullName, string password)
    {
        var temporary = "Tam-" + password;
        var id = (string)(await JsonAsync(await admin.PostAsJsonAsync("/api/admin/users", new { userName, fullName, password = temporary })))["id"]!;
        await ChangeTemporaryAsync(anon, userName, temporary, password);
        return id;
    }

    /// <summary>Lần đăng nhập đầu: dùng mật khẩu tạm rồi đổi sang mật khẩu của người dùng.</summary>
    public static async Task ChangeTemporaryAsync(HttpClient anon, string userName, string temporary, string password)
    {
        var token = (string)(await JsonAsync(await anon.PostAsJsonAsync("/api/auth/login", new { userName, password = temporary })))["token"]!;
        using var change = new HttpRequestMessage(HttpMethod.Post, "/api/me/password") { Content = JsonContent.Create(new { currentPassword = temporary, newPassword = password }) };
        change.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var changed = await anon.SendAsync(change);
        Assert.True(changed.IsSuccessStatusCode, await changed.Content.ReadAsStringAsync());
    }

    private static async Task<JsonNode> JsonAsync(HttpResponseMessage r)
    {
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {text}");
        return JsonNode.Parse(text)!;
    }
}
