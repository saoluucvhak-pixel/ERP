/** Biểu mẫu hợp đồng mua, bán: đọc từ hợp đồng đã lưu và dựng nội dung gửi máy chủ. Hàm thuần để kiểm được "sửa tên không làm mất số khác". */
import { formatMoney, parseMoney } from './money.ts'

export type ContractCategory = 'Quantity' | 'Value' | 'Standard'
export interface ContractLineDraft { itemId: string; qty: string; price: string; discount: string; tax: string; notes?: string | null }
export interface ContractMsDraft { name: string; amount: string; date: string; percentage?: string | null }
export interface ContractForm { id: string | null; version: number | null; name: string; category: ContractCategory; partnerId: string; effective: string; expiration: string; terms: string; total: string
  currency: string; rate: string; signed: string; taxAmount: string; lines: ContractLineDraft[]; ms: ContractMsDraft[] }

/** Hợp đồng đã lưu, phần biểu mẫu cần (khớp `ContractView` của máy chủ). */
export interface SavedContract {
  header: { id: string; name: string; category: ContractCategory; partnerId: string; currency: string; effectiveDate: string; expirationDate: string; totalAmount: string; version: number }
  paymentTerms: string | null; signedDate: string | null; exchangeRate: string; taxAmount: string
  lines: { itemId: string; committedQty: string; unitPrice: string; discountRate: string; taxRate: string; notes: string | null }[]
  milestones: { name: string; percentage: string | null; dueAmount: string; dueDate: string }[]
}

export const emptyContractLine = (): ContractLineDraft => ({ itemId: '', qty: '', price: '', discount: '', tax: '' })
export const contractLineUsed = (l: ContractLineDraft) => !!(l.itemId || l.qty.trim() || l.price.trim())
export const blankContract = (today: string): ContractForm => ({ id: null, version: null, name: '', category: 'Quantity', partnerId: '', effective: today, expiration: '', terms: '', total: '',
  currency: 'VND', rate: '', signed: '', taxAmount: '', lines: [emptyContractLine()], ms: [] })

const shown = (v: string) => (v === '0' ? '' : formatMoney(v))

/** Mở dự thảo để sửa: mọi trường đã lưu đều lên biểu mẫu (cả loại tiền, tỷ giá, ngày ký, tiền thuế, ghi chú dòng, % mốc) để lưu lại không bị đưa về mặc định. */
export const contractFormOf = (v: SavedContract): ContractForm => ({
  id: v.header.id, version: v.header.version, name: v.header.name, category: v.header.category, partnerId: v.header.partnerId, effective: v.header.effectiveDate, expiration: v.header.expirationDate,
  terms: v.paymentTerms ?? '', total: v.header.category === 'Value' ? formatMoney(v.header.totalAmount) : '',
  currency: v.header.currency || 'VND', rate: v.header.currency && v.header.currency !== 'VND' ? formatMoney(v.exchangeRate) : '', signed: v.signedDate ?? '', taxAmount: shown(v.taxAmount),
  lines: v.lines.map(l => ({ itemId: l.itemId, qty: formatMoney(l.committedQty), price: formatMoney(l.unitPrice), discount: shown(l.discountRate), tax: shown(l.taxRate), notes: l.notes })),
  ms: v.milestones.map(m => ({ name: m.name, amount: formatMoney(m.dueAmount), date: m.dueDate, percentage: m.percentage })),
})

/** Nội dung gửi máy chủ, hoặc câu báo lỗi để người dùng sửa trước khi lưu. Bỏ trống tiền thuế là 0; hợp đồng VND tỷ giá là 1. */
export function contractBody(form: ContractForm, kind: 'Sales' | 'Purchase'): { body: Record<string, unknown> } | { error: string } {
  if (!form.name.trim() || !form.partnerId || !form.expiration) return { error: 'Nhập đủ tên hợp đồng, đối tác và ngày hết hạn rồi lưu.' }
  const noItem = form.lines.findIndex(l => !l.itemId && contractLineUsed(l)), noName = form.ms.findIndex(m => !m.name.trim() && m.amount.trim())
  if (noItem >= 0) return { error: `Dòng ${noItem + 1} có số liệu nhưng chưa chọn vật tư.` }
  if (noName >= 0) return { error: `Mốc thanh toán ${noName + 1} có số tiền nhưng chưa có tên.` }
  const money = (t: string) => (t.trim() ? parseMoney(t) : '0')
  const lines = form.lines.filter(l => l.itemId).map(l => ({ itemId: l.itemId, committedQty: parseMoney(l.qty), unitPrice: parseMoney(l.price), discountRate: money(l.discount), taxRate: money(l.tax), notes: l.notes ?? null }))
  const ms = form.ms.filter(m => m.name.trim()).map(m => ({ name: m.name, percentage: m.percentage ?? null, dueAmount: parseMoney(m.amount), dueDate: m.date }))
  const total = form.category === 'Value' ? parseMoney(form.total) : null
  if (lines.some(l => l.committedQty == null || l.unitPrice == null || l.discountRate == null || l.taxRate == null) || ms.some(m => m.dueAmount == null || !m.dueDate) || (form.category === 'Value' && total == null))
    return { error: 'Có ô số hoặc ngày không hợp lệ.' }
  const currency = form.currency || 'VND', foreign = currency !== 'VND'
  const rate = foreign ? parseMoney(form.rate) : '1'
  if (foreign && (rate == null || rate === '0')) return { error: `Hợp đồng bằng ${currency}: nhập tỷ giá lớn hơn 0.` }
  const taxAmount = money(form.taxAmount)
  if (taxAmount == null) return { error: 'Tiền thuế không hợp lệ.' }
  if (form.signed && form.signed > form.expiration) return { error: 'Ngày ký không được sau ngày hết hạn.' }
  return { body: { kind, name: form.name, category: form.category, partnerId: form.partnerId, effectiveDate: form.effective, expirationDate: form.expiration, lines, paymentTerms: form.terms || null,
    totalAmount: total, milestones: ms, currency, exchangeRate: rate, signedDate: form.signed || null, clearSignedDate: !form.signed, taxAmount } }
}
