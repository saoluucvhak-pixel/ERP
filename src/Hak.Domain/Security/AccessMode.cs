namespace Hak.Domain.Security;

/// <summary>
/// Cách mở ERP của cả môi trường dữ liệu (một dòng duy nhất, Id = 1). Chưa có dòng = đăng nhập bằng tài khoản, nên CSDL cũ nâng cấp lên không tự mở trực tiếp.
/// </summary>
public sealed class AccessModeState
{
    public int Id { get; set; } = 1;
    /// <summary>Mở trực tiếp: người giữ máy vào thẳng bằng vé một lần do chương trình trên máy cấp.</summary>
    public bool Direct { get; set; }
    /// <summary>Người dùng ổn định đứng tên mọi thao tác khi mở trực tiếp; cũng là quản trị viên khi bật lại đăng nhập.</summary>
    public Guid? OwnerUserId { get; set; }
    /// <summary>SHA-256 khóa cục bộ của hồ sơ Windows đã khởi tạo. CSDL khôi phục sang máy khác không khớp khóa nên phải đăng nhập.</summary>
    public string? DirectKeyHash { get; set; }
    /// <summary>Chủ sở hữu đã từng đặt mật khẩu: bật lại đăng nhập thì dùng mật khẩu đó, không đặt lại.</summary>
    public bool OwnerHasPassword { get; set; }
    /// <summary>Lúc khởi tạo chọn "dùng một mình": chỉ để gợi ý ở màn tạo công ty, không cấp quyền gì.</summary>
    public bool Solo { get; set; }
    /// <summary>Mọi người dùng phải có mã xác thực lần hai mới làm việc được.</summary>
    public bool RequireTotp { get; set; }
    public DateTime UpdatedAt { get; set; }
}
