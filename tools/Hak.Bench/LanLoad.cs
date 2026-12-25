using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

/// <summary>
/// Đo tải qua HTTP như các máy trạm trong mạng LAN: nhiều người cùng làm việc trên một máy chủ API dùng PostgreSQL. Mỗi người lặp: nghĩ, rồi làm một việc
/// (lập → gửi → duyệt → ghi sổ, xem danh sách, tìm chứng từ, bảng cân đối phát sinh, sổ chi tiết, tuổi nợ). Cứ một số lượt thì hai người cùng duyệt một chứng từ: chỉ một người được.
/// Ngưỡng đạt là đề xuất của công cụ, không phải cam kết hiệu năng: không có lỗi ngoài dự kiến, p95 mỗi yêu cầu thường ≤ <see cref="QuickMs"/> ms, báo cáo ≤ <see cref="ReportMs"/> ms.
/// </summary>
sealed class LanLoad(string baseUrl, Guid companyId, string temporary, IReadOnlyDictionary<string, Guid> accounts, IReadOnlyList<Guid> partners, int thinkMs)
{
    public const double QuickMs = 1_000, ReportMs = 3_000;
    private static readonly HashSet<string> Reports = ["Bảng cân đối phát sinh", "Sổ chi tiết", "Tuổi nợ", "Tìm chứng từ"];
    private readonly HttpClient http = new(new SocketsHttpHandler { MaxConnectionsPerServer = 256 }) { BaseAddress = new Uri(baseUrl), Timeout = TimeSpan.FromSeconds(60) };

    private readonly string password = "Lan-" + Guid.NewGuid().ToString("N");

    public int Posted;
    public int DoubleApprovals, DoubleApprovalMistakes;

    /// <summary>Tài khoản do quản trị tạo phải đổi mật khẩu tạm trước khi làm việc.</summary>
    public async Task PrepareAsync()
    {
        foreach (var user in new[] { "lap", "duyet" })
        {
            var (status, _) = await SendAsync(await LoginAsync(user, temporary), HttpMethod.Post, "/me/password", new { currentPassword = temporary, newPassword = password });
            if (status is not (HttpStatusCode.OK or HttpStatusCode.NoContent)) throw new InvalidOperationException($"Không đổi được mật khẩu tạm của {user}: {(int)status}.");
        }
    }

    private async Task<string> LoginAsync(string user, string? with = null)
    {
        using var r = await http.PostAsJsonAsync("api/auth/login", new { userName = user, password = with ?? password });
        r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
    }

    private async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(string token, HttpMethod method, string path, object? body = null)
    {
        using var q = new HttpRequestMessage(method, "api" + path);
        q.Headers.Authorization = new("Bearer", token); q.Headers.Add("X-Company-Id", companyId.ToString());
        if (body is not null) { q.Content = JsonContent.Create(body); q.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString()); }
        using var r = await http.SendAsync(q);
        var text = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, text.Length > 0 && text[0] is '{' or '[' ? JsonDocument.Parse(text).RootElement : default);
    }

    /// <summary>Chạy một mức số người trong <paramref name="seconds"/> giây; trả các dòng kết quả và true nếu đạt ngưỡng.</summary>
    public async Task<(IReadOnlyList<(string Name, string Value)> Rows, bool Passed)> RunAsync(int users, int seconds)
    {
        var times = new ConcurrentDictionary<string, ConcurrentBag<double>>();
        var errors = new ConcurrentDictionary<string, int>();
        var tokens = await Task.WhenAll(Enumerable.Range(0, users).Select(async _ => (Maker: await LoginAsync("lap"), Checker: await LoginAsync("duyet"))));
        var postedBefore = Posted;
        var clock = Stopwatch.StartNew();

        await Task.WhenAll(Enumerable.Range(0, users).Select(u => Task.Run(async () =>
        {
            var rnd = new Random(7_000 + u);
            var (maker, checker) = tokens[u];
            async Task<JsonElement?> Call(string name, string token, HttpMethod method, string path, object? body = null)
            {
                var t = Stopwatch.GetTimestamp();
                try
                {
                    var (status, json) = await SendAsync(token, method, path, body);
                    times.GetOrAdd(name, _ => []).Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds);
                    if (status == HttpStatusCode.OK) return json;
                    errors.AddOrUpdate($"{name}: {(int)status}", 1, (_, c) => c + 1);
                }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { errors.AddOrUpdate($"{name}: {e.GetType().Name}", 1, (_, c) => c + 1); }
                return null;
            }
            await Task.Delay(rnd.Next(0, Math.Max(1, thinkMs)));
            while (clock.Elapsed.TotalSeconds < seconds)
            {
                switch (rnd.Next(100))
                {
                    case < 45: await PostOneAsync(Call, rnd, maker, checker); break;
                    case < 65: await Call("Danh sách chứng từ", maker, HttpMethod.Get, $"/vouchers?from=2026-01-01&to=2026-12-31&skip={rnd.Next(0, 20) * 50}&take=50"); break;
                    case < 75: await Call("Tìm chứng từ", maker, HttpMethod.Get, "/vouchers?from=2026-06-01&to=2026-06-30&text=thu%20tien&take=50"); break;
                    case < 85: await Call("Bảng cân đối phát sinh", checker, HttpMethod.Get, "/reports/trial-balance?from=2026-01-01&to=2026-12-31"); break;
                    case < 95: await Call("Sổ chi tiết", maker, HttpMethod.Get, $"/reports/account-ledger?accountId={accounts["AR"]}&from=2026-01-01&to=2026-12-31&partnerId={partners[rnd.Next(partners.Count)]}"); break;
                    default: await Call("Tuổi nợ", checker, HttpMethod.Get, "/reports/aging-all?asOf=2026-12-31"); break;
                }
                await Task.Delay(rnd.Next(thinkMs / 2, thinkMs * 3 / 2 + 1));
            }
        })));
        clock.Stop();

        var rows = new List<(string, string)>();
        var passed = errors.IsEmpty;
        foreach (var (name, bag) in times.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            var v = bag.Order().ToList();
            var (p95, limit) = (v[(int)((v.Count - 1) * 0.95)], Reports.Contains(name) ? ReportMs : QuickMs);
            passed &= p95 <= limit;
            rows.Add(($"{users} người: {name}", $"{v.Count} lượt; trung vị {v[v.Count / 2]:N0} ms, p95 {p95:N0} ms, lâu nhất {v[^1]:N0} ms{(p95 <= limit ? "" : $" (vượt ngưỡng {limit:N0} ms)")}"));
        }
        rows.Add(($"{users} người: tổng", $"{Posted - postedBefore} chứng từ ghi sổ trong {clock.Elapsed.TotalSeconds:N0} s; {(errors.IsEmpty ? "không lỗi" : "lỗi: " + string.Join(" | ", errors.Select(e => $"{e.Value}× {e.Key}")))}; {(passed ? "ĐẠT ngưỡng" : "KHÔNG đạt ngưỡng")}"));
        return (rows, passed);
    }

    private async Task PostOneAsync(Func<string, string, HttpMethod, string, object?, Task<JsonElement?>> call, Random rnd, string maker, string checker)
    {
        var (date, amount) = (new DateOnly(2026, 11, 1).AddDays(rnd.Next(0, 28)).ToString("yyyy-MM-dd"), (rnd.Next(1, 5_000) * 1_000).ToString());
        var draft = await call("Lập chứng từ", maker, HttpMethod.Post, "/vouchers", new
        {
            voucherType = "GJ", voucherDate = date, postingDate = date, description = "Đo tải LAN",
            lines = new object[] { new { accountId = accounts["EXP"], side = "D", amount }, new { accountId = accounts["CASH"], side = "C", amount } },
        });
        if (draft is not { } v) return;
        var id = v.GetProperty("id").GetGuid();
        long Version(JsonElement x) => x.GetProperty("rowVersion").GetInt64();
        if (await call("Gửi duyệt", maker, HttpMethod.Post, $"/vouchers/{id}/submit?rowVersion={Version(v)}", null) is not { } sent) return;
        v = sent;
        if (rnd.Next(10) == 0)
        {
            // Hai người bấm Duyệt cùng lúc trên cùng phiên bản: đúng một người được, người kia nhận 409.
            var path = $"/vouchers/{id}/approve?rowVersion={Version(v)}";
            var both = await Task.WhenAll(SendAsync(checker, HttpMethod.Post, path), SendAsync(checker, HttpMethod.Post, path));
            Interlocked.Increment(ref DoubleApprovals);
            if (both.Count(b => b.Status == HttpStatusCode.OK) != 1 || both.Count(b => b.Status == HttpStatusCode.Conflict) != 1) { Interlocked.Increment(ref DoubleApprovalMistakes); return; }
            v = both.Single(b => b.Status == HttpStatusCode.OK).Body;
        }
        else if (await call("Duyệt", checker, HttpMethod.Post, $"/vouchers/{id}/approve?rowVersion={Version(v)}", null) is { } done) v = done;
        else return;
        if (await call("Ghi sổ", checker, HttpMethod.Post, $"/vouchers/{id}/post?rowVersion={Version(v)}", null) is not null) Interlocked.Increment(ref Posted);
    }

    /// <summary>Bật Hak.Api trên cổng trống của máy này, dữ liệu phụ (khóa chủ, tệp đính kèm) ở thư mục tạm. Chuỗi kết nối đi qua biến môi trường, không lên dòng lệnh.</summary>
    public static async Task<(Process Process, string Url)> StartServerAsync(string apiDll, string connection, string dataRoot)
    {
        if (!File.Exists(apiDll)) throw new FileNotFoundException($"Chưa có {apiDll}: chạy `dotnet build -c Release src/Hak.Api` hoặc chỉ đường dẫn bằng --api.");
        using var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        probe.Start(); var url = $"http://127.0.0.1:{((IPEndPoint)probe.LocalEndpoint).Port}/"; probe.Stop();
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Path.GetDirectoryName(apiDll)! };
        foreach (var a in new[] { apiDll, "--urls", url, "--Hak:Environment=Development", "--Hak:Provider=PostgreSQL", "--Hak:DataRoot=" + dataRoot, "--Hak:LoginRateLimitPerMinute=0", "--Logging:LogLevel:Default=Warning" }) start.ArgumentList.Add(a);
        start.Environment["ConnectionStrings__Hak"] = connection;
        var p = Process.Start(start)!;
        p.OutputDataReceived += (_, _) => { }; p.BeginOutputReadLine();
        p.ErrorDataReceived += (_, e) => { if (e.Data is not null) Console.Error.WriteLine(e.Data); }; p.BeginErrorReadLine();
        using var http = new HttpClient();
        for (var wait = Stopwatch.StartNew(); wait.Elapsed.TotalSeconds < 60; await Task.Delay(200))
        {
            if (p.HasExited) throw new InvalidOperationException($"Hak.Api thoát sớm (mã {p.ExitCode}).");
            try { if ((await http.GetAsync(url + "api/health")).IsSuccessStatusCode) return (p, url); } catch (HttpRequestException) { }
        }
        p.Kill(true);
        throw new TimeoutException("Hak.Api không lên sau 60 giây.");
    }
}
