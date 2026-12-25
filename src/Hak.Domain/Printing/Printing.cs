using System.Text.Json;
using System.Text.Json.Serialization;
using Hak.Domain.Common;

namespace Hak.Domain.Printing;

/// <summary>Loại chứng từ có bản chụp thông tin in.</summary>
public static class PrintDocumentTypes
{
    public const string Voucher = "voucher";
    public const string Stock = "stock";
    public const string Payment = "payment";
}

/// <summary>
/// Thông tin danh mục (tên, địa chỉ pháp nhân; tên đối tượng, tài khoản, vật tư, kho) đúng như lúc chứng từ được ghi sổ hoặc duyệt. Bất biến: đổi danh mục sau đó
/// không làm đổi bản in lại. Chứng từ có trước chức năng này không có bản chụp.
/// </summary>
public sealed class DocumentPrintFacts
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string DocumentType { get; set; } = "";
    public Guid DocumentId { get; set; }
    public string FactsJson { get; set; } = "";
    public DateTime CapturedAt { get; set; }
    public Guid CapturedBy { get; set; }
}

public enum PrintTemplateStatus { Draft = 1, Approved = 2, Retired = 3 }

/// <summary>Ô ký: chức danh và dòng ghi chú dưới chức danh. Không có chỗ cho tên hay ảnh chữ ký.</summary>
public sealed record PrintSigner(string Title, string Note);

/// <summary>Phần trình bày công ty được đổi trên mẫu nội bộ. Không chứa số liệu, công thức hay nhãn của mẫu pháp định.</summary>
public sealed record PrintLayout(string Paper = "A4", string Orientation = "auto", decimal FontSize = 10.5m, string Color = "mono", bool ShowAddress = true, bool ShowTaxCode = true,
    IReadOnlyList<PrintSigner>? Signers = null, string Footer = "", int Copies = 1, Guid? LogoId = null)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };

    public string ToJson() => JsonSerializer.Serialize(this, Json);
    public static PrintLayout Parse(string json) => JsonSerializer.Deserialize<PrintLayout>(json, Json)!;

    public PrintLayout Checked()
    {
        static DomainException Bad(string m) => new(ErrorCodes.ValidationFailed, m);
        if (Paper is not ("A4" or "A5" or "A3")) throw Bad("Khổ giấy chỉ nhận A4, A5 hoặc A3.");
        if (Orientation is not ("auto" or "portrait" or "landscape")) throw Bad("Chiều giấy chỉ nhận tự động, dọc hoặc ngang.");
        if (FontSize is < 9 or > 12) throw Bad("Cỡ chữ nội dung từ 9 đến 12 pt.");
        if (Color is not ("mono" or "brand")) throw Bad("Màu chỉ nhận đen trắng hoặc màu nhận diện.");
        if (Copies is < 1 or > 5) throw Bad("Số liên từ 1 đến 5.");
        var footer = (Footer ?? "").Trim();
        if (footer.Length > 200) throw Bad("Ghi chú chân trang tối đa 200 ký tự.");
        var signers = Signers?.Select(s => new PrintSigner((s.Title ?? "").Trim(), (s.Note ?? "").Trim())).ToList();
        if (signers is { Count: > 0 })
        {
            if (signers.Count > 6) throw Bad("Tối đa sáu ô ký.");
            if (signers.Any(s => s.Title.Length is 0 or > 60 || s.Note.Length > 80)) throw Bad("Ô ký phải có chức danh, tối đa 60 ký tự; ghi chú tối đa 80 ký tự.");
        }
        return this with { Footer = footer, Signers = signers is { Count: > 0 } ? signers : null };
    }
}

/// <summary>Một phiên bản mẫu in nội bộ của công ty. Đã duyệt thì không sửa bố cục; đổi thì nhân bản thành phiên bản mới.</summary>
public sealed class PrintTemplate
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string Kind { get; set; } = "";
    public string Name { get; set; } = "";
    public int Version { get; set; }
    public PrintTemplateStatus Status { get; set; } = PrintTemplateStatus.Draft;
    public string LayoutJson { get; set; } = "";
    /// <summary>Áp dụng cho chứng từ có ngày từ ngày này; ấn định lúc duyệt.</summary>
    public DateOnly? EffectiveFrom { get; set; }
    /// <summary>Chứng từ có ngày từ ngày này không dùng mẫu nữa. Chứng từ ngày trước đó vẫn in theo mẫu.</summary>
    public DateOnly? RetiredFrom { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public Guid? ApprovedBy { get; set; }
    public DateTime? RetiredAt { get; set; }
    public Guid? RetiredBy { get; set; }
    public long RowVersion { get; set; }
}

/// <summary>Tệp logo của công ty. Bất biến: đổi logo là thêm tệp mới rồi chọn trong phiên bản mẫu mới, nên chứng từ cũ in lại vẫn mang logo cũ.</summary>
public sealed class PrintLogo
{
    public const int MaxBytes = 300 * 1024;

    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string Name { get; set; } = "";
    public string ContentType { get; set; } = "";
    public byte[] Data { get; set; } = [];
    public string Sha256 { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
}

/// <summary>Phần từng người được tự chọn khi in: máy in và mắt đọc của mình. Null là theo mẫu công ty. Ô ký, địa chỉ, chân trang, logo thuộc mẫu công ty đã duyệt nên không có ở đây.</summary>
public sealed record PrintPersonal(string? Paper = null, string? Orientation = null, decimal? FontSize = null, string? Color = null, int? Copies = null)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };

    [JsonIgnore] public bool IsEmpty => this == new PrintPersonal();
    public PrintLayout Over(PrintLayout company) => company with
    {
        Paper = Paper ?? company.Paper, Orientation = Orientation ?? company.Orientation, FontSize = FontSize ?? company.FontSize, Color = Color ?? company.Color, Copies = Copies ?? company.Copies,
    };
    public string ToJson() => JsonSerializer.Serialize(this, Json);
    public static PrintPersonal Parse(string json) => JsonSerializer.Deserialize<PrintPersonal>(json, Json)!;
}

/// <summary>Tùy chọn in riêng của một người tại một công ty cho một loại bản in. Không phải chứng cứ: sửa, bỏ tự do, không đổi mẫu công ty hay bản in của người khác.</summary>
public sealed class PrintPreference
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid UserId { get; set; }
    public string Kind { get; set; } = "";
    public string ChoiceJson { get; set; } = "";
    public DateTime UpdatedAt { get; set; }
}
