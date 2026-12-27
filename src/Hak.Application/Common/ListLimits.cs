namespace Hak.Application.Common;

public static class ListLimits
{
    /// <summary>
    /// Trần chung của các danh sách trả một lần cho màn hình tự lọc. Trần thấp (200, 300) làm bộ lọc và ô tìm báo "không có" trong khi phiếu cũ vẫn còn;
    /// danh sách có thể vượt mức này (chứng từ, hóa đơn, đơn hàng, phiếu kho, lệnh thanh toán) thì tìm và phân trang ở máy chủ.
    /// </summary>
    public const int Rows = 5_000;
}
