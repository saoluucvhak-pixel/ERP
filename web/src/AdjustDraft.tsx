import { useEffect, useState } from 'react'
import { get, put } from './api'
import { ErrorBox, Modal, ModalClose } from './common'
import { useAction } from './hooks'
import { formatMoney, parseMoney } from './money'
import { MoneyInput } from './MoneyInput'
import { QtyInput } from './QtyInput'
import { useDraftGuard } from './unsaved'

interface Line { lineNo: number; adjustsLineNo: number | null; stockDocumentId: string | null; stockLineNo: number | null; stockQuantity: string | null; amount: string; unitPrice: string; vatAmount: string; description: string | null }
interface Draft { id: string; rowVersion: number; number: string; status: string; kind: string; purpose: 'Return' | 'Discount' | 'Increase'; discountKind: 'Trade' | 'Allowance' | null; adjustmentReason: string; adjustsInvoiceId: string; currency: string | null
  invoiceSeries: string; invoiceNo: string; invoiceDate: string; postingDate: string; description: string; lines: Line[] }

const TITLE = { Return: 'trả hàng', Discount: 'giảm giá', Increase: 'điều chỉnh tăng' }

/** Sửa hóa đơn điều chỉnh, trả hàng còn nháp. Hóa đơn gốc, loại điều chỉnh và phiếu trả hàng giữ nguyên; số lượng trả đổi luôn trên phiếu kho nháp đang gắn. */
export function AdjustDraft({ id, onDone }: { id: string; onDone: (msg?: string) => void }) {
  const [draft, setDraft] = useState<Draft | null>(null)
  const [values, setValues] = useState<Record<number, string>>({})
  const { busy, error, run } = useAction()
  const [dirty, markSaved] = useDraftGuard([draft, values])
  useEffect(() => { run(async () => {
    const d = await get<Draft>(`/invoices/${id}`)
    if (d.status !== 'Draft') throw new Error(`Hóa đơn ${d.number} không còn là nháp. Tải lại danh sách rồi thử lại.`)
    const v = Object.fromEntries(d.lines.map(l => [l.lineNo, formatMoney(d.purpose === 'Return' ? l.stockQuantity : l.amount)]))
    setDraft(d); setValues(v); markSaved([d, v])
  }) }, [id, run, markSaved])
  const set = (p: Partial<Draft>) => setDraft(d => d && { ...d, ...p })
  const save = () => run(async () => {
    if (!draft) return
    const back = draft.purpose === 'Return'
    const lines = draft.lines.map(l => {
      const v = parseMoney(values[l.lineNo] ?? '')
      if (!v || v === '0' || v.startsWith('-')) throw new Error(`Dòng ${l.lineNo}: ${back ? 'số lượng trả lại' : 'số tiền điều chỉnh'} không hợp lệ.`)
      return { originalLineNo: l.adjustsLineNo, returnReceiptId: back ? l.stockDocumentId : null, returnReceiptLineNo: back ? l.stockLineNo : null, amount: back ? null : v, description: l.description, returnQuantity: back ? v : null }
    })
    const saved = await put<{ number: string; total: string; vat: string }>(`/invoices/adjustments/${draft.id}?rowVersion=${draft.rowVersion}`, {
      originalInvoiceId: draft.adjustsInvoiceId, purpose: draft.purpose, discountKind: draft.discountKind, adjustmentReason: draft.adjustmentReason, invoiceSeries: draft.invoiceSeries, invoiceNo: draft.invoiceNo,
      invoiceDate: draft.invoiceDate, postingDate: draft.postingDate, description: draft.description, lines })
    onDone(`Đã lưu sửa đổi ${saved.number} (Nháp): ${formatMoney(saved.total)} + thuế ${formatMoney(saved.vat)}.`)
  })
  return <Modal title={draft ? `Sửa hóa đơn ${TITLE[draft.purpose]} ${draft.number}` : 'Sửa hóa đơn điều chỉnh'} onClose={() => onDone()} busy={busy} dirty={dirty}
    footer={<><ModalClose disabled={busy} /><button className="primary" disabled={busy || !draft} onClick={save}>Lưu sửa đổi</button></>}>
    <ErrorBox error={error} />
    {draft && <>
      <div className="form-row">
        <label>Ký hiệu HĐ<input value={draft.invoiceSeries} onChange={e => set({ invoiceSeries: e.target.value })} /></label>
        <label>Số HĐ<input value={draft.invoiceNo} onChange={e => set({ invoiceNo: e.target.value })} /></label>
        <label>Ngày hóa đơn<input type="date" value={draft.invoiceDate} onChange={e => set({ invoiceDate: e.target.value })} /></label>
        <label>Ngày hạch toán<input type="date" value={draft.postingDate} onChange={e => set({ postingDate: e.target.value })} /></label>
        {draft.purpose === 'Discount' && <label>Bản chất<select value={draft.discountKind ?? 'Allowance'} onChange={e => set({ discountKind: e.target.value as 'Trade' | 'Allowance', adjustmentReason: e.target.value === 'Trade' ? 'CommercialRebate' : 'PriceChange' })}>
          <option value="Trade">Chiết khấu thương mại</option><option value="Allowance">Giảm giá hàng</option></select></label>}
        {draft.purpose !== 'Return' && draft.discountKind !== 'Trade' && <label>Lý do điều chỉnh<select value={draft.adjustmentReason} onChange={e => set({ adjustmentReason: e.target.value })}>
          {!['PriceChange', 'InvoiceError'].includes(draft.adjustmentReason) && <option value={draft.adjustmentReason}>Chưa ghi rõ</option>}
          <option value="PriceChange">Thay đổi giá theo thỏa thuận / chất lượng</option><option value="InvoiceError">Sửa sai hóa đơn đã lập</option></select></label>}
        <label style={{ flex: 1, minWidth: 220 }}>Diễn giải<input value={draft.description} onChange={e => set({ description: e.target.value })} /></label>
      </div>
      <table className="grid"><thead><tr><th>Dòng gốc</th><th>Diễn giải</th><th className="num">{draft.purpose === 'Return' ? 'Số lượng trả lại' : `Số tiền điều chỉnh (${draft.currency ?? 'VND'})`}</th></tr></thead>
        <tbody>{draft.lines.map(l => <tr key={l.lineNo}><td>{l.adjustsLineNo}</td><td>{l.description}</td><td>{draft.purpose === 'Return'
          ? <QtyInput className="num" aria-label={`Số lượng trả dòng ${l.lineNo}`} value={values[l.lineNo] ?? ''} onChange={e => setValues(v => ({ ...v, [l.lineNo]: e.target.value }))} />
          : <MoneyInput aria-label={`Số tiền dòng ${l.lineNo}`} value={values[l.lineNo] ?? ''} onChange={e => setValues(v => ({ ...v, [l.lineNo]: e.target.value }))} />}</td></tr>)}</tbody></table>
      <p className="muted">{draft.purpose === 'Return' ? 'Đổi số lượng thì phiếu kho trả hàng (còn nháp) đổi theo. Phiếu đã ghi sổ thì không đổi được số lượng ở đây.' : 'Hóa đơn gốc và loại điều chỉnh không đổi được. Cần đổi thì hủy nháp này và lập bản khác.'}</p>
    </>}
  </Modal>
}
