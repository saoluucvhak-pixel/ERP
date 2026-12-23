namespace Hak.Api;

/// <summary>Tham số danh sách trên URL ("a,b,c"). Giá trị lạ trả 400 thay vì âm thầm bỏ qua và trả về danh sách không lọc.</summary>
public static class QueryLists
{
    public static List<T> Enums<T>(string? csv) where T : struct, Enum =>
        Parts(csv).Select(p => Enum.TryParse<T>(p, true, out var v) && Enum.IsDefined(v) ? v : throw new BadHttpRequestException($"Trạng thái '{p}' không hợp lệ.")).Distinct().ToList();

    public static List<Guid> Ids(string? csv, int max = 200)
    {
        var ids = Parts(csv).Select(p => Guid.TryParse(p, out var v) ? v : throw new BadHttpRequestException($"Mã hồ sơ '{p}' không hợp lệ.")).Distinct().ToList();
        return ids.Count <= max ? ids : throw new BadHttpRequestException($"Tối đa {max} hồ sơ mỗi lần.");
    }

    private static string[] Parts(string? csv) => (csv ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
