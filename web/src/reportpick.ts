import { today } from './money.ts'

export interface FormRef { id: string; code: string; version: number; name: string; status: string }

/** Mỗi mã mẫu một bản: bản đã xác minh mới nhất, chưa có thì bản mới nhất. Giữ thứ tự mã của danh sách. */
export function latestForms<T extends FormRef>(defs: readonly T[]): T[] {
  const best = new Map<string, T>()
  for (const d of defs) {
    const now = best.get(d.code), verified = d.status === 'Verified'
    if (!now || (verified === (now.status === 'Verified') ? d.version > now.version : verified)) best.set(d.code, d)
  }
  return [...best.values()]
}

const FAMILY = /^(B\d\d)([AB])?-DNN?(?=-|$)/i
/** Họ của mẫu báo cáo tài chính (B01, B02, B03, B09). Mẫu khi không hoạt động liên tục (KLT) và mẫu tự lập không có họ. */
export const familyOf = (code: string) => FAMILY.exec(code)?.[1].toUpperCase() ?? null

/**
 * Các mẫu công ty có thể chạy khi gọi theo họ. Có mẫu năm (B01-DN) thì bỏ mẫu giữa niên độ (B01A-DN) và mẫu phụ (B03-DN-GT) của cùng chế độ;
 * TT133 chỉ có B01a, B01b nên cả hai còn lại. Nhiều hơn một mẫu thì người dùng tự chọn, không đoán chế độ.
 */
export function formsOf<T extends FormRef>(defs: readonly T[], family: string): T[] {
  const mine = latestForms(defs).filter(d => familyOf(d.code) === family)
  return ['DN', 'DNN'].flatMap(regime => {
    const own = mine.filter(d => new RegExp(`-${regime}(-|$)`, 'i').test(d.code)), main = own.filter(d => d.code.toUpperCase() === `${family}-${regime}`)
    return main.length ? main : own
  })
}

/** Kỳ mặc định khi mở thẳng một mẫu: từ đầu năm đến hôm nay, như ô chọn kỳ của màn Báo cáo theo mẫu. */
export const yearToDate = (definitionId: string) => ({ definitionId, from: `${today().slice(0, 4)}-01-01`, to: today() })
