/** Có hiện tab MT / BDMT không: công ty có vật tư đo độ khô, còn dòng chờ kết quả đo, hoặc người dùng đang mở thẳng tab này (ô tìm chức năng). */
export const showsDryness = (items: readonly { tracksDryness?: boolean }[], open: boolean, pending: number) => open || pending > 0 || items.some(i => i.tracksDryness)
