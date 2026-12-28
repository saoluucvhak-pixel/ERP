/** Phân bổ chi phí sản xuất chung cho nhiều đối tượng: phần không phụ thuộc giao diện. Số phân bổ do máy chủ tính. */
export const BASIS_VI = { OutputQuantity: 'Sản lượng thành phẩm nhập kho', DirectMaterial: 'Nguyên vật liệu trực tiếp', DirectLabour: 'Nhân công trực tiếp', Manual: 'Tỷ lệ, hệ số, giờ công hoặc giờ máy nhập tay' } as const
export type OverheadBasis = keyof typeof BASIS_VI

/** Đối tượng gửi máy chủ. Chỉ tiêu thức nhập tay mới gửi hệ số; hệ số trống hoặc sai thì báo lỗi, không coi là 0. */
export function sharesBody(basis: OverheadBasis, objects: string[], weights: Record<string, string>, parse: (v: string) => string | null): { costObjectId: string; weight: string | null }[] {
  return objects.map(costObjectId => {
    if (basis !== 'Manual') return { costObjectId, weight: null }
    const weight = parse(weights[costObjectId] ?? '')
    if (weight == null) throw new Error('Nhập hệ số cho từng đối tượng nhận phân bổ.')
    return { costObjectId, weight }
  })
}
