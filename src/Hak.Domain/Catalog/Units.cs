namespace Hak.Domain.Catalog;

/// <summary>
/// Đơn vị tính trong danh mục của công ty. Mã là chữ hiện trên vật tư và chứng từ (tấn, cái, thùng): không đổi sau khi lập để vật tư và chứng từ cũ không lệch;
/// tên là cách đọc đầy đủ. Hệ số quy đổi không nằm ở đây mà theo từng vật tư (1 thùng của hàng A có thể là 12 cái, của hàng B là 24 cái).
/// </summary>
public sealed class UnitOfMeasure
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public long RowVersion { get; set; }
}
