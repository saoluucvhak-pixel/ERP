/** Lãi lỗ theo hợp đồng: phần không phụ thuộc giao diện. */
export type Basis = 'NetRevenue' | 'Quantity' | 'Cost' | 'Manual'
export const BASIS_VI: Record<Basis, string> = { NetRevenue: 'Doanh thu thuần', Quantity: 'Sản lượng (cùng đơn vị tính)', Cost: 'Giá vốn', Manual: 'Nhập trọng số (ví dụ giờ công)' }

/** Mã tài khoản gõ cách nhau bằng dấu phẩy, chấm phẩy hoặc khoảng trắng. */
export const accountCodes = (text: string) => text.split(/[\s,;]+/).map(c => c.trim()).filter(c => c.length > 0)
