using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Hak.Api.Remote;

public sealed class AcmeException(string message) : Exception(message);

/// <summary>
/// Xin chứng chỉ theo chuẩn ACME (RFC 8555) bằng cách trả lời kiểm tra HTTP-01. Tên miền dùng loại mặc định của nơi cấp;
/// địa chỉ IP phải dùng loại "shortlived" (khoảng 6 ngày) theo quy định của Let's Encrypt.
/// </summary>
public sealed class AcmeClient(HttpClient http, Uri directoryUrl, ECDsa account, TimeSpan pollEvery)
{
    private JsonNode directory = new JsonObject();
    private string? nonce, accountUrl;

    public async Task<X509Certificate2Collection> OrderAsync(string address, string? email, IDictionary<string, string> challenges, CancellationToken ct)
    {
        directory = JsonNode.Parse(await http.GetStringAsync(directoryUrl, ct))!;
        var contact = string.IsNullOrWhiteSpace(email) ? null : new JsonArray($"mailto:{email.Trim()}");
        var register = new JsonObject { ["termsOfServiceAgreed"] = true };
        if (contact is not null) register["contact"] = contact;
        accountUrl = (await PostAsync(Link("newAccount"), register, ct)).Location ?? throw new AcmeException("Nơi cấp chứng chỉ không trả địa chỉ tài khoản.");

        var isIp = IPAddress.TryParse(address, out var ip);
        var request = new JsonObject { ["identifiers"] = new JsonArray(new JsonObject { ["type"] = isIp ? "ip" : "dns", ["value"] = address }) };
        if (isIp) request["profile"] = "shortlived";
        var order = await PostAsync(Link("newOrder"), request, ct);
        var orderUrl = order.Location ?? throw new AcmeException("Nơi cấp chứng chỉ không trả địa chỉ đơn.");
        foreach (var url in order.Body["authorizations"]!.AsArray().Select(a => (string)a!)) await AuthorizeAsync(url, challenges, ct);

        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var csr = new CertificateRequest("", key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        if (isIp) names.AddIpAddress(ip!); else names.AddDnsName(address);
        csr.CertificateExtensions.Add(names.Build());
        var state = await PostAsync((string)order.Body["finalize"]!, new JsonObject { ["csr"] = Encode(csr.CreateSigningRequest()) }, ct);
        for (var i = 0; (string?)state.Body["status"] is not "valid"; i++)
        {
            if ((string?)state.Body["status"] is "invalid" || i >= 60) throw new AcmeException("Nơi cấp chứng chỉ từ chối đơn. " + Problem(state.Body["error"]));
            await Task.Delay(pollEvery, ct);
            state = await PostAsync(orderUrl, null, ct);
        }
        return LeafFirst((await PostAsync((string)state.Body["certificate"]!, null, ct)).Text, key);
    }

    /// <summary>Chứng chỉ của khóa vừa tạo đứng đầu, kèm khóa riêng; các chứng chỉ khác theo sau. Không tin thứ tự nơi cấp trả về.</summary>
    public static X509Certificate2Collection LeafFirst(string pem, ECDsa key)
    {
        var all = new X509Certificate2Collection();
        try { all.ImportFromPem(pem); } catch (CryptographicException) { throw new AcmeException("Nơi cấp trả về chứng chỉ không đọc được."); }
        var mine = key.ExportSubjectPublicKeyInfo();
        var leaf = all.FirstOrDefault(c => c.PublicKey.ExportSubjectPublicKeyInfo().AsSpan().SequenceEqual(mine)) ?? throw new AcmeException("Nơi cấp không trả về chứng chỉ của khóa vừa gửi.");
        return [leaf.CopyWithPrivateKey(key), .. all.Where(c => c != leaf)];
    }

    private async Task AuthorizeAsync(string url, IDictionary<string, string> challenges, CancellationToken ct)
    {
        var authorization = (await PostAsync(url, null, ct)).Body;
        if ((string?)authorization["status"] is "valid") return;
        var challenge = authorization["challenges"]!.AsArray().FirstOrDefault(c => (string?)c!["type"] == "http-01") ?? throw new AcmeException("Nơi cấp chứng chỉ không cho kiểm tra bằng HTTP.");
        var token = (string)challenge["token"]!;
        challenges[token] = $"{token}.{Thumbprint()}";
        try
        {
            await PostAsync((string)challenge["url"]!, new JsonObject(), ct);
            for (var i = 0; ; i++)
            {
                authorization = (await PostAsync(url, null, ct)).Body;
                if ((string?)authorization["status"] is "valid") return;
                if ((string?)authorization["status"] is not "pending" || i >= 60)
                    throw new AcmeException("Nơi cấp chứng chỉ không vào được máy này qua cổng 80. " + Problem(authorization["challenges"]!.AsArray().Select(c => c!["error"]).FirstOrDefault(e => e is not null)));
                await Task.Delay(pollEvery, ct);
            }
        }
        finally { challenges.Remove(token); }
    }

    private static string Problem(JsonNode? error) => error is null ? "" : $"({(string?)error["detail"]})";
    private string Link(string name) => (string?)directory[name] ?? throw new AcmeException($"Nơi cấp chứng chỉ thiếu mục {name}.");

    private JsonObject Jwk()
    {
        var q = account.ExportParameters(false).Q;
        return new JsonObject { ["crv"] = "P-256", ["kty"] = "EC", ["x"] = Encode(q.X!), ["y"] = Encode(q.Y!) };   // thứ tự chữ cái theo RFC 7638
    }
    private string Thumbprint() => Encode(SHA256.HashData(Encoding.UTF8.GetBytes(Jwk().ToJsonString())));
    private static string Encode(byte[] b) => System.Buffers.Text.Base64Url.EncodeToString(b);

    /// <param name="payload">null = đọc (POST-as-GET).</param>
    private async Task<(JsonNode Body, string Text, string? Location)> PostAsync(string url, JsonNode? payload, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            if (nonce is null)
            {
                using var head = await http.SendAsync(new HttpRequestMessage(HttpMethod.Head, Link("newNonce")), ct);
                nonce = head.Headers.GetValues("Replay-Nonce").First();
            }
            var header = new JsonObject { ["alg"] = "ES256", ["nonce"] = nonce, ["url"] = url };
            if (accountUrl is null) header["jwk"] = Jwk(); else header["kid"] = accountUrl;
            var (p, d) = (Encode(Encoding.UTF8.GetBytes(header.ToJsonString())), payload is null ? "" : Encode(Encoding.UTF8.GetBytes(payload.ToJsonString())));
            var body = new JsonObject { ["protected"] = p, ["payload"] = d, ["signature"] = Encode(account.SignData(Encoding.ASCII.GetBytes($"{p}.{d}"), HashAlgorithmName.SHA256)) };
            using var content = new StringContent(body.ToJsonString());
            content.Headers.ContentType = new MediaTypeHeaderValue("application/jose+json");
            using var response = await http.PostAsync(url, content, ct);
            nonce = response.Headers.TryGetValues("Replay-Nonce", out var n) ? n.First() : null;
            var text = await response.Content.ReadAsStringAsync(ct);
            var json = response.Content.Headers.ContentType?.MediaType?.EndsWith("json", StringComparison.Ordinal) == true ? Json(text) : new JsonObject();
            if (response.IsSuccessStatusCode) return (json, text, response.Headers.Location?.ToString());
            if (((string?)json["type"])?.EndsWith(":badNonce", StringComparison.Ordinal) == true && attempt < 5) continue;
            throw new AcmeException($"Nơi cấp chứng chỉ trả lỗi {(int)response.StatusCode}. {Problem(json)}");
        }
    }
    private static JsonNode Json(string text) { try { return JsonNode.Parse(text) ?? new JsonObject(); } catch (JsonException) { return new JsonObject(); } }
}
