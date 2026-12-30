using System.Collections;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Metadata;

namespace Hak.Api;

/// <summary>
/// Khi một thao tác ghi hỏng vì lỗi không lường trước, xét xem nội dung gửi lên có thiếu trường bắt buộc không. Thiếu thì đó là lỗi của người gọi:
/// trả 400 kèm tên trường thay vì "Lỗi hệ thống". Chỉ chạy sau khi đã lỗi nên không đổi cách xử lý của yêu cầu đang chạy đúng.
/// </summary>
public static class MissingFields
{
    /// <summary>Nội dung lớn hơn mức này không giữ lại để xét: tệp nhập, gói số liệu có phần kiểm tra riêng.</summary>
    private const int MaxBody = 64 * 1024;
    private const int MaxDepth = 6, MaxNames = 10;

    /// <summary>Giữ nội dung nhỏ để đọc lại được sau khi lỗi.</summary>
    public static void Keep(HttpRequest request)
    {
        if (request.ContentLength is > 0 and <= MaxBody && request.HasJsonContentType()) request.EnableBuffering(MaxBody);
    }

    /// <summary>
    /// Thiếu trường chỉ giải thích được lỗi null: NullReferenceException, ArgumentNullException, hoặc cơ sở dữ liệu từ chối giá trị trống ở cột bắt buộc
    /// (SQLite "NOT NULL constraint failed", PostgreSQL 23502). Lỗi khác là lỗi hệ thống thật, giữ 500 để không che lỗi.
    /// </summary>
    public static bool CanExplain(Exception ex) => ex is NullReferenceException or ArgumentNullException
        || ex is Microsoft.EntityFrameworkCore.DbUpdateException { InnerException: var inner } && inner is not null
           && (inner is Microsoft.Data.Sqlite.SqliteException { SqliteErrorCode: 19 } && inner.Message.Contains("NOT NULL constraint failed", StringComparison.Ordinal)
               || inner is Npgsql.PostgresException { SqlState: "23502" });

    public static async Task<IReadOnlyList<string>> FindAsync(HttpContext http)
    {
        var type = http.GetEndpoint()?.Metadata.GetMetadata<IAcceptsMetadata>()?.RequestType;
        if (type is null || !http.Request.Body.CanSeek) return [];
        try
        {
            http.Request.Body.Position = 0;
            using var doc = await JsonDocument.ParseAsync(http.Request.Body);
            var missing = new List<string>();
            Check(type, doc.RootElement, "", 0, missing);
            return missing;
        }
        catch (JsonException) { return []; }
    }

    private static void Check(Type type, JsonElement json, string path, int depth, List<string> missing)
    {
        if (depth > MaxDepth || missing.Count >= MaxNames) return;
        if (ItemType(type) is { } item)
        {
            if (json.ValueKind != JsonValueKind.Array) return;
            var i = 0;
            foreach (var element in json.EnumerateArray())
            {
                i++;
                if (element.ValueKind == JsonValueKind.Null && !item.IsValueType) { if (missing.Count < MaxNames) missing.Add($"{path}[{i}]"); }
                else Check(item, element, $"{path}[{i}]", depth + 1, missing);
            }
            return;
        }
        if (json.ValueKind != JsonValueKind.Object || type.Assembly.GetName().Name?.StartsWith("Hak.", StringComparison.Ordinal) != true) return;
        // Kiểu dữ liệu gửi lên là record: trường bắt buộc là tham số kiểu tham chiếu không cho phép trống và không có giá trị mặc định.
        var constructor = type.GetConstructors().OrderByDescending(c => c.GetParameters().Length).FirstOrDefault();
        var nullability = new NullabilityInfoContext();
        foreach (var p in constructor?.GetParameters() ?? [])
        {
            if (missing.Count >= MaxNames) return;
            var name = path.Length == 0 ? Camel(p.Name!) : $"{path}.{Camel(p.Name!)}";
            var given = json.EnumerateObject().Where(x => string.Equals(x.Name, p.Name, StringComparison.OrdinalIgnoreCase)).Select(x => (JsonElement?)x.Value).LastOrDefault();
            if (given is { ValueKind: not JsonValueKind.Null } value) Check(Nullable.GetUnderlyingType(p.ParameterType) ?? p.ParameterType, value, name, depth + 1, missing);
            else if (!p.HasDefaultValue && !p.ParameterType.IsValueType && nullability.Create(p).WriteState == NullabilityState.NotNull) missing.Add(name);
        }
    }

    private static Type? ItemType(Type type) =>
        type == typeof(string) || !typeof(IEnumerable).IsAssignableFrom(type) ? null
        : type.IsArray ? type.GetElementType()
        : type.IsGenericType && type.GetGenericArguments() is [var only] ? only : null;

    private static string Camel(string name) => JsonNamingPolicy.CamelCase.ConvertName(name);
}
