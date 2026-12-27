/** Hạch toán bảng thanh toán hàng đại lý, ký gửi (01-BH): các việc của bên có hàng và bên nhận bán. */
export type ConsignmentStep = 'Sale' | 'CostOfSale' | 'Commission' | 'Collection' | 'CommissionIncome'
export interface StepRow { step: ConsignmentStep; amount: string | null; document: { type: 'invoice' | 'voucher'; id: string; number: string; status: string } | null }
export interface ConsignmentPreview { step: ConsignmentStep; date: string; net: string; vat: string; problems: string[]; notes: string[]; fingerprint: string
  lines: { accountCode: string; accountName: string; side: 'D' | 'C'; amount: string; description: string }[]
  goods: { code: string; name: string; unit: string; onHand: string; onHandValue: string; sold: string; cost: string; left: string }[] }
export interface ConsignmentGoods { accountCode: string; ledgerBalance: string; difference: string | null
  rows: { partnerId: string; partnerCode: string; partnerName: string; itemId: string; itemCode: string; itemName: string; unit: string; sent: string; returned: string; sold: string; quantity: string; value: string | null }[] }

export const STEP_VI: Record<ConsignmentStep, { label: string; entry: string }> = {
  Sale: { label: 'Doanh thu hàng đã bán', entry: 'Hóa đơn bán nháp cho đại lý: Nợ phải thu / Có doanh thu, thuế GTGT' },
  CostOfSale: { label: 'Giá vốn hàng đã bán', entry: 'Chứng từ nháp: Nợ giá vốn (632) / Có hàng gửi đi bán (157)' },
  Commission: { label: 'Hoa hồng trả đại lý', entry: 'Hóa đơn mua nháp của đại lý: Nợ chi phí bán hàng (641), thuế GTGT / Có phải trả' },
  Collection: { label: 'Tiền bán hàng phải trả bên giao', entry: 'Chứng từ nháp: Nợ tiền hoặc phải thu khách / Có phải trả bên giao (331)' },
  CommissionIncome: { label: 'Hoa hồng được hưởng', entry: 'Hóa đơn bán nháp cho bên giao: Nợ phải thu / Có doanh thu (511), thuế GTGT' },
}
export const isInvoiceStep = (s: ConsignmentStep) => s === 'Sale' || s === 'Commission' || s === 'CommissionIncome'
/** Chỉ hóa đơn công ty phát hành mới chọn được "lấy số khi phát hành điện tử". */
export const issuesInvoice = (s: ConsignmentStep) => s === 'Sale' || s === 'CommissionIncome'

export interface StepForm { date: string; vatRate: string; included: boolean; series: string; no: string; invoiceDate: string; dueDate: string; awaitIssue: boolean; accountId: string; customerId: string }
/** Phần gửi lên của một việc; ô không thuộc việc đó thì bỏ. `rate`: thuế suất đã đọc, null là trống. */
export const stepBody = (step: ConsignmentStep, f: StepForm, rate: string | null) => ({ step, date: f.date || null, dueDate: f.dueDate || null,
  ...(isInvoiceStep(step) ? { vatRate: rate, vatIncluded: f.included, awaitIssue: issuesInvoice(step) && f.awaitIssue, ...(issuesInvoice(step) && f.awaitIssue ? {} : { invoiceSeries: f.series.trim(), invoiceNo: f.no.trim() }), invoiceDate: f.invoiceDate || null } : {}),
  ...(step === 'Collection' ? { accountId: f.accountId || null, customerId: f.customerId || null } : {}) })
