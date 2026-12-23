import type { NavIntent, NavKind } from './navIntents'

/** Nút "Mở" của bảng kiểm đóng kỳ: mang theo kỳ và điều kiện đúng như máy chủ đã đếm, để danh sách mở ra khớp con số trên bảng kiểm. */
export interface CheckLink { label: string; screen: string; kind?: NavKind; intent?: NavIntent }
export interface ClosePeriod { id: string; startDate: string; endDate: string }

export function checkLinks(code: string, screen: string, p: ClosePeriod): CheckLink[] {
  const dates = { from: p.startDate, to: p.endDate }
  const one = (intent?: NavIntent, kind?: NavKind): CheckLink[] => [{ label: 'Mở', screen, kind, intent }]
  switch (code) {
    case 'VOUCHERS_PENDING': return one({ list: { status: 'Submitted,Approved', ...dates } })
    case 'VOUCHERS_DRAFT': return one({ list: { status: 'Draft', ...dates } })
    case 'STOCK_DRAFT': return one({ stockTab: 'docs', list: { status: 'Draft', ...dates } })
    // Bảng kiểm đếm chung hai chiều; màn Hóa đơn luôn thuộc một chiều nên có hai nút.
    case 'INVOICE_DRAFT': return (['Sales', 'Purchase'] as const).map(kind => ({ label: kind === 'Sales' ? 'Mở hóa đơn bán' : 'Mở hóa đơn mua', screen, kind, intent: { list: { status: 'Draft', ...dates } } }))
    case 'DELIVERED_NOT_INVOICED': return one(undefined, 'Sales')
    case 'GRNI_CARRYOVER': return one(undefined, 'Purchase')
    case 'INVENTORY_GL': return one({ stockTab: 'summary', list: dates, periodId: p.id })
    case 'COSTING_PENDING': return one({ stockTab: 'costing', periodId: p.id })
    case 'BANK_UNMATCHED': return one({ tab: 'recon', list: dates })
    case 'PAYMENTS_IN_TRANSIT': return one({ tab: 'orders', list: { status: 'SentToBank,ExecutedByBank' } })
    case 'SUBLEDGER_GL': case 'ASSET_GL': case 'LOAN_GL': return one({ list: { to: p.endDate } })
    case 'DEPRECIATION_RUN': case 'LOAN_INTEREST_RUN': case 'VAT_OFFSET': return one({ periodId: p.id, tab: code === 'VAT_OFFSET' ? 'offset' : undefined })
    case 'CLOSING_VOUCHER': return []     // làm ngay ở màn đang mở, bằng nút "Tạo bút toán kết chuyển" của kỳ
    default: return one()
  }
}
