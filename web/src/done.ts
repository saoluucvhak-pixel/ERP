import type { NavIntent } from './navIntents'

/** Kết quả một thao tác: nội dung chi tiết (số chứng từ, số tiền) kèm nút mở đúng hồ sơ vừa tạo theo ID máy chủ trả về. */
export interface Done { text: string; links?: { label: string; screen: string; kind?: 'Sales' | 'Purchase'; intent: NavIntent }[] }
export const voucherLink = (id: string, number?: string | null) => ({ label: `Mở ${number ?? 'chứng từ'}`, screen: 'vouchers', intent: { open: { type: 'voucher' as const, id } } })
/** Thông báo đơn giản là chuỗi; có hồ sơ vừa tạo thì là Done kèm nút mở. */
export type Info = Done | string | null
/** Thông báo của một thao tác: cố định, hoặc dựng từ kết quả máy chủ trả về (số chứng từ, ID để mở đúng hồ sơ). */
export type DoneOf = Info | ((result: any) => Info)
export const doneOf = (msg: DoneOf, result: unknown): Info => (typeof msg === 'function' ? msg(result) : msg)
