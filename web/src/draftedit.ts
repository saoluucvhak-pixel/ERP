/** Mở lại nháp để sửa, hoặc chép thành nháp mới. Hàm thuần: máy chủ vẫn kiểm mọi điều kiện khi lưu. */
import type { Candidate, LineDraft } from './invoiceLines.ts'
import { formatMoney } from './money.ts'
import type { OrderLineDraft } from './orderLines.ts'
import type { StockLineDraft } from './stockLines.ts'
import { formatLots, type LotPick } from './lots.ts'

/** Bản nháp đang sửa: lưu đúng ID và phiên bản đã mở. */
export interface Editing { id: string; rowVersion: number; number: string; replaces?: boolean }
const rate = (v: string | null | undefined) => (v == null ? '' : v.replace('.', ','))

export interface SavedOrderLine { lineNo: number; itemId: string; quantity: string; basis: string; unitPrice: string; vatRate: string | null; discountPercent?: string | null; description?: string | null }
/** Dòng đơn trên màn hình kèm phần màn hình không có ô nhập (chiết khấu, diễn giải) để không bị mất khi lưu lại. */
export interface OrderEditLine extends OrderLineDraft { kept?: { itemId: string; discountPercent: string | null; description: string | null } }
export const orderEditLines = (lines: SavedOrderLine[]): OrderEditLine[] => [...lines].sort((a, b) => a.lineNo - b.lineNo).map(l => ({
  itemId: l.itemId, qty: formatMoney(l.quantity), basis: l.basis === 'Bdmt' ? 'Bdmt' : 'Quantity', price: formatMoney(l.unitPrice), vat: rate(l.vatRate), disc: rate(l.discountPercent),
  kept: { itemId: l.itemId, discountPercent: l.discountPercent ?? null, description: l.description ?? null } }))
/** Đổi sang vật tư khác thì chiết khấu và diễn giải của vật tư cũ không còn đúng. */
export const keptOf = (l: OrderEditLine) => (l.kept && l.kept.itemId === l.itemId ? { discountPercent: l.kept.discountPercent, description: l.kept.description } : { discountPercent: null, description: null })

export interface SavedStockLine { lineNo: number; description?: string | null; itemId: string; quantity: string; amount?: string | null; counterAccountId?: string | null; orderId?: string | null; orderLineNo?: number | null; sourceInvoiceId?: string | null; lots?: LotPick[] | null; costCenterId?: string | null }
/** Diễn giải dòng không có ô nhập trên màn phiếu kho nên được mang theo để lưu lại không mất. */
export interface StockEditLine extends StockLineDraft { note?: string | null; lots?: string; costCenterId?: string }
/** `copy`: phiếu mới không mang theo liên kết đơn hàng (lượng còn lại của đơn đã khác). `serialOf`: vật tư nào theo dõi số sê-ri, để hiện lại lô đúng dạng. */
export const stockEditLines = (lines: SavedStockLine[], copy = false, serialOf: (itemId: string) => boolean = () => false): StockEditLine[] => [...lines].sort((a, b) => a.lineNo - b.lineNo).map(l => ({
  itemId: l.itemId, quantity: formatMoney(l.quantity), amount: l.amount ? formatMoney(l.amount) : '', counterAccountId: l.counterAccountId ?? '',
  orderLine: !copy && l.orderId ? `${l.orderId}:${l.orderLineNo}` : '', note: l.description ?? null, ...(l.lots?.length ? { lots: formatLots(l.lots, serialOf(l.itemId)) } : {}), ...(l.costCenterId ? { costCenterId: l.costCenterId } : {}) }))

export interface SavedInvoiceLine { lineNo: number; description?: string | null; stockDocumentId: string | null; stockLineNo: number | null; stockQuantity: string | null; basis: string; basisQuantity: string; unitPrice: string; accountId: string | null; vatRate: string | null
  discountPercent?: string | null; discountAmount?: string | null; orderId?: string | null; orderLineNo?: number | null; itemId?: string | null; isPassThroughFee?: boolean; costCenterId?: string | null; salesContractId?: string | null }
/** Dòng hóa đơn nháp gắn lại đúng nguồn; nguồn không còn trong danh sách thì giữ khóa để màn hình báo, không âm thầm bỏ liên kết. */
export const invoiceEditLines = (lines: SavedInvoiceLine[], candidates: Candidate[]): LineDraft[] => [...lines].sort((a, b) => a.lineNo - b.lineNo).map(l => {
  const c = l.stockDocumentId ? candidates.find(x => x.stock?.stockDocumentId === l.stockDocumentId && x.stock.lineNo === l.stockLineNo)
    : l.orderId ? candidates.find(x => x.service?.orderId === l.orderId && x.service?.orderLineNo === l.orderLineNo) : undefined
  const linked = !!(l.stockDocumentId || l.orderId)
  return {
    candidate: c?.key ?? (linked ? `gone:${l.stockDocumentId ?? l.orderId}:${l.stockLineNo ?? l.orderLineNo}` : ''), basis: l.basis === 'Bdmt' ? 'Bdmt' : 'Quantity', price: formatMoney(l.unitPrice), vat: rate(l.vatRate),
    qty: formatMoney(l.stockDocumentId ? l.stockQuantity ?? l.basisQuantity : l.basisQuantity), accountId: linked ? '' : l.accountId ?? '', description: l.description ?? '',
    discPct: rate(l.discountPercent), discAmt: l.discountPercent == null && l.discountAmount && l.discountAmount !== '0' ? formatMoney(l.discountAmount) : '',
    ...(!linked && l.isPassThroughFee && l.itemId ? { feeItemId: l.itemId, accountId: '' } : {}), ...(l.costCenterId ? { costCenterId: l.costCenterId } : {}), ...(l.salesContractId ? { salesContractId: l.salesContractId } : {}),
  }
})
