/** Gợi ý tài khoản cho vai trò theo số hiệu (legal/TT99-2025, legal/TT133-2016, mục ánh xạ vai trò). Chỉ điền sẵn ô chọn; kế toán trưởng xem lại rồi mới lưu. */
interface Acc { id: string; code: string; name: string; isPostable: boolean; isActive?: boolean }

const BY_CODE: Record<string, string[]> = {
  AR_TRADE: ['131'], AP_TRADE: ['3311', '331'], CASH_DEFAULT: ['1111', '111'], VAT_INPUT: ['1331'], VAT_OUTPUT: ['33311'], CIT_PAYABLE: ['3334'], SALES_REVENUE: ['511'], SALES_RETURNS: ['521'], SALES_DISCOUNT: ['521'],
  BAD_DEBT_PROVISION: ['2293'], BAD_DEBT_EXPENSE: ['6426'], BAD_DEBT_RECOVERY: ['711'], INVENTORY_PROVISION: ['2294'], INVENTORY_PROVISION_EXPENSE: ['632'], INVENTORY_SURPLUS: ['3381'], INVENTORY_SHORTAGE: ['1381'],
  COGS: ['632'], ADVANCE: ['141'], FX_REVALUATION: ['413'], PROD_MATERIAL_DIRECT: ['621'], CONSIGNMENT_GOODS: ['157'], CONSIGNMENT_COMMISSION: ['641'], CONSIGNMENT_INCOME: ['5113', '511'], ASSET_REVALUATION: ['412'], ASSET_REVALUATION_GAIN: ['711'], ASSET_REVALUATION_LOSS: ['811'], FX_REALIZED_GAIN: ['515'], FX_REALIZED_LOSS: ['635'], PAYROLL_EXPENSE_DIRECT_LABOR: ['622'], PAYROLL_EXPENSE_FACTORY_OVERHEAD: ['6271', '627'], PAYROLL_EXPENSE_CONSTRUCTION: ['2412'], PAYROLL_PAYABLE: ['334'], PAYROLL_SI_PAYABLE: ['3383'], PAYROLL_HI_PAYABLE: ['3384'], PAYROLL_UNION_PAYABLE: ['3382'], PAYROLL_PIT_PAYABLE: ['3335'],
  // Thuế ngành, thuế nhà thầu: chỉ gợi ý vai trò có số hiệu rõ trong danh mục; chi phí nhận thuế không được khấu trừ, thuế TNDN nhà thầu tùy công ty mở chi tiết nên để trống.
  RESOURCE_TAX_PAYABLE: ['3336'], PASSTHROUGH_FEE_PAYABLE: ['3339'], TAX_PENALTY_EXPENSE: ['811'], FCT_VAT_PAYABLE: ['33311'],
}
/** Số hiệu khác nhau giữa các chế độ hoặc do công ty tự mở: tìm theo tên. */
const BY_NAME: Record<string, { prefix: string; name: RegExp }> = { GRNI: { prefix: '331', name: /chưa có hóa đơn/i }, PAYROLL_UI_PAYABLE: { prefix: '338', name: /thất nghiệp/i } }

/** Vai trò → ID tài khoản. Không chắc (nhiều tài khoản chi tiết, không có số hiệu) thì không gợi ý. */
export function roleHints(roles: string[], accounts: Acc[]): Record<string, string> {
  const usable = accounts.filter(a => a.isPostable && a.isActive !== false), selling = accounts.some(a => a.code === '641')   // TT133 không có 641: 6421 là chi phí bán hàng
  const only = (list: Acc[]) => list.length === 1 ? list[0] : undefined
  const pick = (role: string) => {
    const named = BY_NAME[role]
    if (named) return only(usable.filter(a => a.code.startsWith(named.prefix) && named.name.test(a.name)))
    const codes = role === 'PAYROLL_EXPENSE_GENERAL' ? [selling ? '6421' : '6422'] : BY_CODE[role] ?? []
    for (const c of codes) { const hit = usable.find(a => a.code === c) ?? only(usable.filter(a => a.code.startsWith(c))); if (hit) return hit }
  }
  return Object.fromEntries(roles.flatMap(r => { const a = pick(r); return a ? [[r, a.id]] : [] }))
}

/** Lỗi do công ty chưa khai thiết lập: tab ở màn Thiết lập để khai. */
type SetupTab = 'roles' | 'auto' | 'stock' | 'years'
const FIXES: Record<string, SetupTab> = { RULE_ROLE_UNMAPPED: 'roles', RULE_MISSING: 'auto', COSTING_POLICY_MISSING: 'stock', PERIOD_NOT_FOUND: 'years' }
export const setupFix = (code: string): SetupTab | null => FIXES[code] ?? null
