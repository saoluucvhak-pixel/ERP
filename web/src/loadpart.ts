/** Tải một phần của chương trình lúc cần. Tải hỏng (máy chủ vừa cập nhật, mất mạng LAN) thì báo cách xử lý, không để lộ lỗi của trình duyệt. */
export const loadPart = <T>(part: Promise<T>): Promise<T> => part.catch(() => {
  throw new Error('Không tải được phần này của chương trình. Kiểm tra kết nối tới máy chủ; nếu máy chủ vừa cập nhật thì lưu việc đang làm rồi tải lại trang.')
})
