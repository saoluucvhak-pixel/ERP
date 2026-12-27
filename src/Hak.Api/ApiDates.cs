using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Hak.Api;

/// <summary>
/// Ngày trong nội dung gửi lên: năm phải từ 1900 đến 2200. Gõ dở ô ngày của trình duyệt cho ra năm 0002, 0026…, máy chủ phải từ chối chứ không lưu
/// thành ngày hóa đơn hay hạn thanh toán.
/// </summary>
public sealed class DateInRangeConverter : JsonConverter<DateOnly>
{
    private const int First = 1900, Last = 2200;

    public override DateOnly Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var text = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
        if (!DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
            throw new JsonException($"Ngày '{text}' không hợp lệ: cần dạng năm-tháng-ngày, ví dụ 2026-12-31.");
        return d.Year is >= First and <= Last ? d : throw new JsonException($"Ngày {d:dd/MM/yyyy} không hợp lệ: năm phải từ {First} đến {Last}.");
    }

    public override void Write(Utf8JsonWriter writer, DateOnly value, JsonSerializerOptions options)
        => writer.WriteStringValue(value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

    /// <summary>
    /// Ngày trên đường dẫn (điều kiện lọc, ngày báo cáo). Chỉ chặn hai đầu của lịch, nơi phép cộng trừ ngày bị tràn: người dùng gõ năm thì trình duyệt
    /// gửi lần lượt 0002, 0020, 0202 rồi mới tới 2026, báo lỗi ở từng bước là làm phiền.
    /// </summary>
    public static async Task GuardQuery(HttpContext http, RequestDelegate next)
    {
        foreach (var (_, values) in http.Request.Query)
            foreach (var v in values)
                if (v is { Length: 10 } && DateOnly.TryParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && d.Year is < 2 or > 9990)
                    throw new BadHttpRequestException($"Ngày {d:dd/MM/yyyy} không hợp lệ.");
        await next(http);
    }
}
