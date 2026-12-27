import type { NavIntent } from './navIntents'

/** Cross-screen jump (e.g. trial balance row → account ledger): App registers `go`, the target screen consumes `ledger` once on mount. */
/** kind: hướng bán/mua của phân hệ đang mở (Bán hàng → 'Sales', Mua hàng → 'Purchase'); các màn dùng chung (hợp đồng, đơn hàng, hóa đơn, nghiệm thu, chiết khấu) lấy làm giá trị ban đầu. */
/** Điều hướng giữa các màn. Mọi dữ liệu mang theo nằm trong `intent`, chỉ được đặt SAU khi người dùng đồng ý rời màn (App.go); hủy rời màn thì không còn gì sót lại. */
/** `reopen`: dựng lại màn kể cả khi đang mở đúng nó (ô tìm kiếm), chỉ hỏi khi còn nội dung chưa lưu. Trả về false khi người dùng chọn ở lại. */
export const navStore: { go?: (screen: string, kind?: 'Sales' | 'Purchase', intent?: NavIntent, options?: { reopen?: boolean }) => void | Promise<boolean>; intent?: NavIntent; intentDest?: string; kind?: 'Sales' | 'Purchase'; dialogs?: { password?: () => void; totp?: () => void } } = {}
