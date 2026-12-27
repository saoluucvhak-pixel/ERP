import type { CSSProperties } from 'react'
import { get } from './api'
import { formatDate } from './money'
import { moneyUnit, pageName, type PrintLayout } from './printlayout'

/** Dữ liệu một bản in do máy chủ dựng: tên gọi đúng lúc ghi sổ hoặc duyệt, tiền thật vào ra, mẫu có hiệu lực vào ngày chứng từ. */
export interface PrintData {
  type: string; id: string; factsFrozen: boolean; legacy: boolean; capturedAt: string | null; functionalCurrency: string; functionalCurrencyName: string
  facts: { company: { name: string; taxCode: string | null; address: string | null }
    partners: Record<string, { code: string; name: string; taxCode: string | null; address: string | null }>; accounts: Record<string, { code: string; name: string; cash: boolean }>
    items: Record<string, { code: string; name: string; unit: string }>; warehouses: Record<string, { code: string; name: string }>; payer: { bankName: string; accountNo: string; accountName: string } | null }
  money: { inward: boolean; amount: string; currency: string | null; currencyName: string | null; foreignAmount: string | null; rate: string | null } | null
  attachedCount: number | null
  stockLines: { lineNo: number; itemId: string; quantity: string; description: string | null; orderNumber: string | null; unitPrice: string | null; value: string | null }[] | null
  /** Chế độ kế toán của năm chứa ngày chứng từ; null khi phần mềm chưa có bộ mẫu của chế độ đó. */ regime: string | null; debitAccounts: string[] | null; creditAccounts: string[] | null
  valuesHidden: boolean; layout: PrintLayout; layoutName: string; /** data URI của logo theo mẫu công ty. */ logo: string | null; /** Khổ, cỡ chữ, màu, số liên có phần theo tùy chọn riêng của người in. */ personal: boolean
}

export const loadPrint = (type: 'voucher' | 'stock' | 'payment', id: string) => get<PrintData>(`/print-data/${type}/${id}`)
export const loadTablePrint = () => get<PrintData>('/print-data/table')
/** Đầu trang và cách trình bày của một mẫu chứng từ Phụ lục I tại ngày lập. */
export const loadForm = (kind: string, date: string) => get<PrintData>(`/print-data/form/${encodeURIComponent(kind)}?date=${date}`)
/** Dữ liệu cho bản in thử: pháp nhân thật, cách trình bày đang thử và đúng logo của nó. */
export async function loadSample(layout: PrintLayout): Promise<PrintData> {
  const [d, logo] = await Promise.all([loadTablePrint(), layout.logoId ? get<{ data: string }>(`/print-logos/${layout.logoId}`) : null])
  return { ...d, layout, logo: logo?.data ?? null }
}
export const functionalUnit = (d: PrintData) => moneyUnit(d.functionalCurrency, d.functionalCurrencyName)
/** "Ngày 05 tháng 03 năm 2026", cách ghi ngày trên phiếu. */
export const longDate = (iso: string) => { const [d, m, y] = formatDate(iso).split('/'); return `Ngày ${d} tháng ${m} năm ${y}` }
/** Khổ giấy, cỡ chữ của mẫu áp cho một phần trang in. */
export const sheetStyle = (layout: PrintLayout, orientation: 'portrait' | 'landscape', fontSize = Number(layout.fontSize)) => ({ page: pageName(layout.paper, orientation), '--print-font': `${fontSize}pt`, '--print-sign': layout.paper === 'A5' ? '17mm' : '26mm' }) as CSSProperties
