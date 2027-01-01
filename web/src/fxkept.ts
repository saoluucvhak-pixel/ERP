import { parseMoney } from './money.ts'

export type KeptIssue = 'None' | 'Payment' | 'Verify'
export interface KeptOption { allocation: 'Proportional' | 'UnprovisionedFirst' | 'ProvisionedFirst'; foreign: string; book: string }
/** Khoản không đánh giá lại. amount có giá trị = chỉ phần nguyên tệ đó (nợ phải thu đã trích lập dự phòng). change: đổi phần đang giữ. keptBook: giá trị ghi sổ gốc, chỉ khi hồ sơ cũ thiếu cơ sở. */
export interface Kept { reason: string; amount?: string; change?: boolean; allocation?: KeptOption['allocation']; keptBook?: string }
export const ALLOCATION_VI: Record<KeptOption['allocation'], string> = {
  Proportional: 'Trừ đều theo tỷ lệ', UnprovisionedFirst: 'Trừ phần chưa dự phòng trước', ProvisionedFirst: 'Trừ phần đã dự phòng trước',
}

/** Nội dung gửi máy chủ; ô trống hoặc gõ sai thì báo lỗi, không tự hiểu là 0. */
export function exclusionsOf(excluded: Record<string, Kept>) {
  return Object.entries(excluded).map(([lineId, x]) => {
    const foreignAmount = x.amount === undefined ? null : parseMoney(x.amount)
    if (x.amount !== undefined && !foreignAmount) throw new Error(x.change ? 'Nhập phần giữ nguyên mới bằng nguyên tệ; không còn giữ thì nhập 0.' : 'Nhập số nguyên tệ của phần nợ đã trích lập dự phòng.')
    const keptBook = x.keptBook === undefined ? null : parseMoney(x.keptBook)
    if (x.keptBook !== undefined && !keptBook && foreignAmount !== '0') throw new Error('Nhập giá trị ghi sổ gốc của phần giữ nguyên theo hồ sơ đã xác minh.')
    return { lineId, reason: x.reason.trim(), foreignAmount, change: !!x.change, allocation: x.allocation ?? null, keptBook: foreignAmount === '0' ? null : keptBook }
  })
}
