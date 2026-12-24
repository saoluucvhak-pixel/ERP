/** Mục đang dùng để chọn trên chứng từ mới; mục đã ngừng dùng chỉ còn hiện khi chứng từ đang mở vẫn giữ nó. */
export const choices = <T extends { id: string; isActive?: boolean }>(list: T[], selected?: string | null): T[] => list.filter(x => x.isActive !== false || x.id === selected)
