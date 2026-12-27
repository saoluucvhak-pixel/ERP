using System.Text.Json;
using Hak.Application.Security;
using Npgsql;

namespace Hak.Api;

/// <summary>Loại cơ sở dữ liệu chọn ở màn Quản trị. <paramref name="SqliteFile"/> là tên tệp trong thư mục dữ liệu, không kèm đường dẫn, để chép thư mục dữ liệu sang ổ khác vẫn mở đúng tệp. Mật khẩu PostgreSQL mã hóa bằng khóa chủ, không bao giờ ở dạng rõ.</summary>
public sealed record DatabaseSettings(string Provider, string? SqliteFile = null, string? Host = null, int Port = 5432, string? Database = null, string? UserName = null, string? ProtectedPassword = null, string SslMode = "Prefer", string? AttachmentsPath = null)
{
    public bool IsPostgres => Provider == "PostgreSQL";
}

/// <summary>Tệp cạnh dữ liệu của máy chạy ERP. Không đặt trong cơ sở dữ liệu vì phải đọc được trước khi mở cơ sở dữ liệu.</summary>
public sealed class DatabaseStore(string path)
{
    public DatabaseSettings? Read()
    {
        if (!File.Exists(path)) return null;
        try { return JsonSerializer.Deserialize<DatabaseSettings>(File.ReadAllText(path)); }
        catch (JsonException ex) { throw new InvalidOperationException($"Tệp chọn cơ sở dữ liệu {path} bị hỏng: {ex.Message}. Khôi phục tệp này từ bản sao; không xóa, vì xóa thì phần mềm mở lại dữ liệu SQLite cũ."); }
    }

    public void Save(DatabaseSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, path, overwrite: true);
    }

    public static string ConnectionString(DatabaseSettings s, string? password) => new NpgsqlConnectionStringBuilder
    {
        Host = s.Host, Port = s.Port, Database = s.Database, Username = s.UserName, Password = password, SslMode = Enum.Parse<SslMode>(s.SslMode), Timeout = 15,
    }.ConnectionString;
}

/// <summary>Khóa chủ của máy này nằm ở tệp nào; <paramref name="ByConfiguration"/>: khai bằng Hak:SecretKey nên không thay được bằng tệp.</summary>
public sealed record KeyLocation(string File, bool ByConfiguration);

/// <summary>Nơi đang mở dữ liệu. <paramref name="ByConfiguration"/>: khai bằng Hak:Provider hoặc biến môi trường nên màn Quản trị chỉ hiện, không đổi được.</summary>
public sealed record DatabaseLocation(string Kind, string Where, bool ByConfiguration, string DataDirectory, string Attachments, bool AttachmentsByConfiguration);
