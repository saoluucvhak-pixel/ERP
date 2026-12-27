using Hak.Domain.Common;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;

namespace Hak.Api;

/// <summary>
/// Kích thước tối đa của nội dung gửi lên. Mặc định đủ cho mọi biểu mẫu; đường nhận tệp hoặc gói dữ liệu lớn khai riêng bằng <see cref="LargeBody"/>.
/// Kestrel áp giới hạn khi đọc; <see cref="Guard"/> từ chối ngay khi độ dài khai báo đã vượt và trả câu giải thích tiếng Việt.
/// </summary>
public static class RequestLimits
{
    public const long Default = 2 * 1024 * 1024;
    /// <summary>Nhập Excel, gói chứng từ, gói lương, hóa đơn điện tử, sao kê: bằng mức trước đây của máy chủ.</summary>
    public const long Import = 30_000_000;

    public static TBuilder LargeBody<TBuilder>(this TBuilder b, long bytes = Import) where TBuilder : IEndpointConventionBuilder => b.WithMetadata(new RequestSizeLimitAttribute(bytes));

    private static long For(HttpContext http) => http.GetEndpoint()?.Metadata.GetMetadata<IRequestSizeLimitMetadata>()?.MaxRequestBodySize ?? Default;

    public static async Task Guard(HttpContext http, RequestDelegate next)
    {
        if (http.Request.ContentLength > For(http)) { await RefuseAsync(http); return; }
        await next(http);
        // Gửi không khai độ dài: Kestrel dừng giữa chừng, phần đọc JSON của ASP.NET trả 413 không kèm nội dung.
        if (http.Response is { StatusCode: StatusCodes.Status413PayloadTooLarge, HasStarted: false, ContentType: null }) await RefuseAsync(http);
    }

    public static Task RefuseAsync(HttpContext http)
    {
        http.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
        return http.Response.WriteAsJsonAsync(new { code = ErrorCodes.ValidationFailed, message = $"Nội dung gửi lên quá lớn (tối đa {For(http) / 1_000_000} MB). Chia nhỏ tệp rồi gửi lại; chưa ghi gì.", errors = Array.Empty<object>() });
    }
}
