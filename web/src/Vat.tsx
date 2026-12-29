import { useCallback, useEffect, useState } from 'react'
import { applySuggestions, type Suggestion } from './vatDraft'
import { get, post, postRaw, put, type Period } from './api'
import { askText } from './ask'
import { AccountSelect, ErrorBox, ExportButton, FlowStrip, ShowHint } from './common'
import { useAction, useCatalog } from './hooks'
import { navStore } from './nav'
import { eInvoiceFromXml, type EInvoiceJson } from './einvoicexml'
import { formatDate, formatMoney, parseMoney, today, optionalRate } from './money'
import { MoneyInput } from './MoneyInput'
import { QtyInput } from './QtyInput'
import { useFresh } from './fresh'
import { intentTab } from './opentarget'
import { offsetBody, type Apportionment } from './taxbudget'
import { ApportionmentTable, VatInputMarks } from './VatMarks'

const DIFF_VI: Record<string, string> = {
  MissingInBooks: 'Có HĐĐT, chưa ghi sổ', MissingEInvoice: 'Có trong sổ, không có HĐĐT', AmountDifference: 'Lệch tiền hàng', VatDifference: 'Lệch thuế',
  PeriodDifference: 'Lệch kỳ', CancelledButRecorded: 'HĐĐT đã hủy/thay thế nhưng vẫn ghi sổ', PartnerTaxCodeMissing: 'Thiếu MST đối tượng', DeclarationDifference: 'Lệch tờ khai', SupplementalFilingNeeded: 'Cần kiểm tra khai bổ sung kỳ gốc', TaxTreatmentReviewNeeded: 'Cần xác định lý do và kỳ kê khai', AdjustmentSignReviewNeeded: 'Cần xác minh dấu hóa đơn điều chỉnh',
}
const MEASURE_VI: Record<string, string> = { None: '(không so sánh)', InputAmountBeforeVat: 'Tiền hàng đầu vào', InputVat: 'Thuế GTGT đầu vào', OutputAmountBeforeVat: 'Doanh số đầu ra', OutputVat: 'Thuế GTGT đầu ra' }
const firstOfMonth = () => today().slice(0, 8) + '01'

/** Thuế GTGT: đối chiếu 3 nguồn HĐĐT – sổ – tờ khai, bảng kê từ sổ, nhập dữ liệu HĐĐT, ghi nhận số đã kê khai. Không lập tờ khai chính thức. */
export function VatView() {
  const [tab, setTab] = useState(() => intentTab(['rec', 'offset', 'listing', 'import', 'decl'], 'rec'))
  const tabs = { rec: 'Đối chiếu 3 nguồn', offset: 'Khấu trừ thuế cuối kỳ', listing: 'Bảng kê từ sổ', import: 'Nhập dữ liệu HĐĐT', decl: 'Dự thảo tờ khai' } as const
  return (
    <>
      <div className="toolbar"><h2>Thuế GTGT</h2>
        {(Object.keys(tabs) as (keyof typeof tabs)[]).map(k => <button key={k} className={tab === k ? 'primary' : ''} onClick={() => setTab(k)}>{tabs[k]}</button>)}
      </div>
      {tab === 'rec' && <Reconciliation />}
      {tab === 'offset' && <Offset />}
      {tab === 'listing' && <Listing />}
      {tab === 'import' && <ImportEInvoices />}
      {tab === 'decl' && <Declarations />}
    </>
  )
}

interface Diff { type: string; direction: string | null; key: string; eInvoiceAmount: string | null; booksAmount: string | null; eInvoiceVat: string | null; booksVat: string | null; difference: string; suggestion: string }

function Reconciliation() {
  const [from, setFrom] = useState(firstOfMonth())
  const [to, setTo] = useState(today())
  const { value, ready, load: fetchData } = useFresh<{ data: { matched: number; isClean: boolean; differences: Diff[] }; sum: { outputVat: string | null; inputVat: string | null; netPayable: string | null; note: string } }>(`${from}|${to}`)
  const data = value?.data, sum = value?.sum
  const { busy, error, run } = useAction()
  const load = () => run(() => fetchData(async () => ({ data: await get(`/vat/reconciliation?from=${from}&to=${to}`), sum: await get(`/vat/payable-summary?from=${from}&to=${to}`) })))
  const m = (v: string | null) => (v == null ? '' : formatMoney(v))
  return (
    <>
      <div className="toolbar">
        <label>Từ ngày<input type="date" value={from} onChange={e => setFrom(e.target.value)} /></label>
        <label>Đến ngày<input type="date" value={to} onChange={e => setTo(e.target.value)} /></label>
        <button className="primary" disabled={busy} onClick={load}>Đối chiếu</button>
        <ExportButton fileName={`Doi_chieu_GTGT_${from}_${to}`} sheet="Đối chiếu GTGT" title="Đối chiếu hóa đơn điện tử với sổ thuế GTGT" subtitle={`Từ ngày ${formatDate(from)} đến ngày ${formatDate(to)}`} disabled={!ready}
          columns={[{ header: 'Loại sai lệch', width: 26 }, { header: 'Hóa đơn / chỉ tiêu', width: 30 }, { header: 'Tiền HĐĐT', numeric: true }, { header: 'Tiền sổ', numeric: true }, { header: 'Thuế HĐĐT', numeric: true }, { header: 'Thuế sổ', numeric: true }, { header: 'Chênh lệch', numeric: true }, { header: 'Hướng xử lý', width: 60 }]}
          rows={(data?.differences ?? []).map(d => [DIFF_VI[d.type] ?? d.type, d.key, d.eInvoiceAmount, d.booksAmount, d.eInvoiceVat, d.booksVat, d.difference, d.suggestion])} />
      </div>
      <FlowStrip steps={[
        { label: 'Hóa đơn đầu vào, đầu ra (từ chu trình mua, bán)', journal: true, screen: 'trade', count: 'thuế ghi theo hóa đơn' },
        { label: 'Bảng kê từ sổ', journal: false, count: 'mua vào, bán ra theo kỳ' },
        { label: 'Nhập hóa đơn điện tử (XML)', journal: false, count: 'chứng cứ gốc, không sửa' },
        { label: 'Đối chiếu 3 nguồn (sổ, tờ khai, hóa đơn điện tử)', journal: false, count: 'lệch kỳ, thiếu, thừa' },
        { label: 'Tờ khai GTGT (số đã kê khai)', journal: false, count: 'nộp thì khóa, bổ sung khi sai' },
      ]} />
      <ErrorBox error={error} />
      {!error && !sum && <p className="muted">Chọn khoảng ngày, rồi bấm Đối chiếu.</p>}
      {sum && <div className={sum.netPayable == null ? 'msg error' : 'panel'}>Thuế phát sinh trong kỳ theo sổ: đầu ra <strong>{sum.outputVat == null ? 'chưa có dữ liệu' : formatMoney(sum.outputVat)}</strong>, đầu vào <strong>{sum.inputVat == null ? 'chưa có dữ liệu' : formatMoney(sum.inputVat)}</strong>, chênh lệch <strong>{sum.netPayable == null ? 'chưa tính được' : formatMoney(sum.netPayable)}</strong> <span className="muted">· {sum.note}</span></div>}
      {data && <>
        <div className={`msg ${data.isClean ? 'ok' : 'error'}`}>{data.isClean ? `Khớp hoàn toàn (${data.matched} hóa đơn).` : `${data.matched} hóa đơn khớp; ${data.differences.length} sai lệch cần xử lý.`}</div>
        <div className="scroll"><table className="grid">
          <thead><tr><th>Loại sai lệch</th><th>Hóa đơn / chỉ tiêu</th><th className="num">Tiền HĐĐT</th><th className="num">Tiền sổ</th><th className="num">Thuế HĐĐT</th><th className="num">Thuế sổ</th><th className="num">Chênh lệch</th><th>Hướng xử lý</th></tr></thead>
          <tbody>{data.differences.map((d, i) => <tr key={i}><td>{DIFF_VI[d.type] ?? d.type}</td><td>{d.key}</td><td className="num">{m(d.eInvoiceAmount)}</td><td className="num">{m(d.booksAmount)}</td>
            <td className="num">{m(d.eInvoiceVat)}</td><td className="num">{m(d.booksVat)}</td><td className="num">{m(d.difference)}</td><td style={{ whiteSpace: 'normal', minWidth: 280 }}>{d.suggestion}</td></tr>)}</tbody>
        </table></div>
      </>}
    </>
  )
}

interface ListRow { invoiceId: string; number: string; counterpartyTaxCode: string | null; counterpartyName: string; series: string; invoiceNo: string; invoiceDate: string; postingDate: string; receivedDate: string | null; purpose: string; amountBeforeVat: string; vatAmount: string; byRate: { rate: string; amount: string; vat: string }[] }

function Listing() {
  const [direction, setDirection] = useState<'Input' | 'Output'>('Input')
  const [from, setFrom] = useState(firstOfMonth())
  const [to, setTo] = useState(today())
  const { value: rows, ready, load: fetchRows } = useFresh<ListRow[]>(`${direction}|${from}|${to}`)
  const { busy, error, run } = useAction()
  const load = () => run(() => fetchRows(() => get(`/vat/listing?direction=${direction}&from=${from}&to=${to}`)))
  return (
    <>
      <div className="toolbar">
        <label>Loại<select value={direction} onChange={e => setDirection(e.target.value as typeof direction)}><option value="Input">Đầu vào</option><option value="Output">Đầu ra</option></select></label>
        <label>Từ ngày<input type="date" value={from} onChange={e => setFrom(e.target.value)} /></label>
        <label>Đến ngày<input type="date" value={to} onChange={e => setTo(e.target.value)} /></label>
        <button className="primary" disabled={busy} onClick={load}>Xem</button>
        <ExportButton fileName={`Bang_ke_${direction === 'Input' ? 'vao' : 'ra'}_${from}_${to}`} sheet={direction === 'Input' ? 'Bảng kê vào' : 'Bảng kê ra'} title={direction === 'Input' ? 'Bảng kê hóa đơn mua vào' : 'Bảng kê hóa đơn bán ra'} subtitle={`Từ ngày ${formatDate(from)} đến ngày ${formatDate(to)}`} disabled={!ready}
          columns={[{ header: 'Ký hiệu', width: 12 }, { header: 'Số HĐ', width: 12 }, { header: 'Ngày HĐ' }, { header: 'Ngày hạch toán' }, { header: 'Ngày nhận CKTM NCC' }, { header: 'MST', width: 16 }, { header: 'Tên', width: 36 }, { header: 'Thuế suất' }, { header: 'Tiền hàng', numeric: true }, { header: 'Thuế', numeric: true }]}
          rows={(rows ?? []).flatMap(r => r.byRate.map(b => [r.series, r.invoiceNo, r.invoiceDate, r.postingDate, r.receivedDate ?? '', r.counterpartyTaxCode ?? '', r.counterpartyName, b.rate === 'KCT' ? 'KCT' : b.rate + '%', b.amount, b.vat]))} />
      </div>
      <ErrorBox error={error} />
      <ShowHint shown={rows || busy || error} />
      {rows && <div className="scroll"><table className="grid">
        <thead><tr><th>Ký hiệu/Số HĐ</th><th>Ngày HĐ</th><th>Ngày HT</th><th>Ngày nhận CKTM NCC</th><th>MST</th><th>Tên</th><th>Thuế suất</th><th className="num">Tiền hàng</th><th className="num">Thuế</th></tr></thead>
        <tbody>{rows.flatMap(r => r.byRate.map(b => <tr key={r.invoiceId + b.rate}><td>{r.series}/{r.invoiceNo}{r.purpose !== 'Normal' ? ` (${r.purpose})` : ''}</td><td>{formatDate(r.invoiceDate)}</td><td>{formatDate(r.postingDate)}</td><td>{r.receivedDate ? formatDate(r.receivedDate) : '—'}</td>
          <td>{r.counterpartyTaxCode ?? <span className="muted">thiếu MST</span>}</td><td>{r.counterpartyName}</td><td>{b.rate === 'KCT' ? 'KCT' : b.rate + '%'}</td><td className="num">{formatMoney(b.amount)}</td><td className="num">{formatMoney(b.vat)}</td></tr>))}</tbody>
      </table></div>}
    </>
  )
}

interface ImportOutcome { imported: number; duplicates: number; statusChanges: number; rejected: string[] }
interface XmlRow { file: string; invoice?: EInvoiceJson; errors: string[] }

function ImportEInvoices() {
  const [direction, setDirection] = useState<'Input' | 'Output'>('Input')
  const [xmlRows, setXmlRows] = useState<XmlRow[]>([])
  const pickXml = async (files: FileList | null) => {
    if (!files) return
    setXmlRows(await Promise.all([...files].map(async f => ({ file: f.name, ...eInvoiceFromXml(await f.text(), direction) }))))
  }
  const [text, setText] = useState('')
  const [result, setResult] = useState<ImportOutcome | null>(null)
  const { busy, error, setError, run } = useAction()
  const sendXml = () => run(async () => {
    const good = xmlRows.filter(r => r.invoice)
    // postRaw: gửi nguyên văn một lần (máy chủ băm nội dung để chặn nhập lại), cùng cách xử lý hết phiên, đổi công ty và mất kết nối như mọi thao tác khác.
    const body = await postRaw<ImportOutcome>('/vat/einvoices/import', JSON.stringify({ sourceName: `XML ${good.length} tệp: ${good.map(r => r.file).join(', ').slice(0, 200)}`, invoices: good.map(r => ({ ...r.invoice, direction })) }))
    setResult(body); setXmlRows([])
  })
  const send = () => run(async () => {
    try { JSON.parse(text) } catch { setError(new Error('Nội dung không phải JSON hợp lệ.')); return }
    // Send the raw text: the server fingerprints the exact file content to block re-import.
    setResult(await postRaw<ImportOutcome>('/vat/einvoices/import', text))
  })
  return (
    <>
      <ErrorBox error={error} />
      {result && <div className={`msg ${result.rejected.length ? 'error' : 'ok'}`}>Đã nhập {result.imported}, trùng {result.duplicates}, đổi trạng thái {result.statusChanges}, từ chối {result.rejected.length}.
        {result.rejected.length > 0 && <ul>{result.rejected.map((r, i) => <li key={i}>{r}</li>)}</ul>}</div>}
      <div className="panel">
        <strong>Nhập từ tệp XML hóa đơn điện tử</strong>
        <div className="form-row">
          <label>Loại hóa đơn<select value={direction} onChange={e => { setDirection(e.target.value as typeof direction); setXmlRows([]) }}><option value="Input">Đầu vào (mua)</option><option value="Output">Đầu ra (bán)</option></select></label>
          <label>Chọn các tệp .xml<input type="file" accept=".xml,text/xml" multiple onChange={e => pickXml(e.target.files)} /></label>
        </div>
        {xmlRows.length > 0 && <>
          <div className="scroll"><table className="grid">
            <thead><tr><th>Tệp</th><th>Ký hiệu/Số</th><th>Ngày</th><th>Người bán</th><th className="num">Tiền hàng</th><th className="num">Thuế</th><th>Tính chất</th><th>Kết quả đọc</th></tr></thead>
            <tbody>{xmlRows.map((r, i) => <tr key={i}><td>{r.file}</td><td>{r.invoice ? `${r.invoice.series}/${r.invoice.number}` : ''}</td><td>{formatDate(r.invoice?.issueDate)}</td>
              <td>{r.invoice ? `${r.invoice.sellerTaxCode} – ${r.invoice.sellerName}` : ''}</td><td className="num">{formatMoney(r.invoice?.amountBeforeVat)}</td><td className="num">{formatMoney(r.invoice?.vatAmount)}</td>
              <td>{r.invoice && ({ Original: 'Gốc', Replacement: 'Thay thế', Adjustment: 'Điều chỉnh' })[r.invoice.status]}</td>
              <td style={{ whiteSpace: 'normal', color: r.errors.length ? 'var(--danger)' : 'var(--ok)' }}>{r.errors.length ? r.errors.join(' ') : 'Đọc được'}</td></tr>)}</tbody>
          </table></div>
          <button className="primary" style={{ marginTop: 8 }} disabled={busy || !xmlRows.some(r => r.invoice)} onClick={sendXml}>Nhập {xmlRows.filter(r => r.invoice).length} hóa đơn đọc được</button>
          <p className="muted">Hãy đối chiếu vài dòng với hóa đơn gốc trước khi nhập. Tệp lỗi không được nhập. Định dạng XML chưa được kiểm chứng trên tệp thật của mọi nhà cung cấp hóa đơn điện tử.</p>
        </>}
      </div>
      <div className="panel">
        <p className="muted">Hoặc dán JSON theo <code>schemas/e-invoice-import.schema.json</code>: {'{ "sourceName": "...", "invoices": [ { "direction": "Input", "sellerTaxCode": "...", "series": "...", "number": "...", "issueDate": "2026-10-01", "amountBeforeVat": "...", "vatAmount": "...", "totalPayment": "...", "status": "Original", "rates": [...] } ] }'}. Số tiền dạng chuỗi.</p>
        <textarea aria-label="Dữ liệu hóa đơn điện tử" rows={12} style={{ width: '100%', fontFamily: 'monospace' }} value={text} onChange={e => setText(e.target.value)} />
        <button className="primary" disabled={busy || !text.trim()} onClick={send}>Nhập</button>
      </div>
    </>
  )
}

interface Decl { id: string; rowVersion: number; periodFrom: string; periodTo: string; status: string; filingReference: string | null; lines: { indicatorCode: string; label: string; declaredAmount: string; measure: string; vatRate: string | null }[] }
interface LineDraft { code: string; label: string; amount: string; measure: string; rate: string }

function Declarations() {
  const [list, setList] = useState<Decl[]>([])
  const [from, setFrom] = useState(firstOfMonth())
  const [to, setTo] = useState(today())
  const [lines, setLines] = useState<LineDraft[]>([{ code: '', label: '', amount: '', measure: 'None', rate: '' }])
  const [info, setInfo] = useState('')
  const [editing, setEditing] = useState<{ id: string; rowVersion: number } | null>(null)   // bản nháp đang mở; phiên bản đã xem được gửi lại khi lưu
  const { busy, error, setError, run } = useAction()
  const load = useCallback(() => run(async () => setList(await get<Decl[]>('/vat/declarations'))), [run])
  const edit = (d: Decl) => {
    setEditing({ id: d.id, rowVersion: d.rowVersion }); setFrom(d.periodFrom); setTo(d.periodTo); setInfo('')
    setLines(d.lines.map(l => ({ code: l.indicatorCode, label: l.label, amount: formatMoney(l.declaredAmount), measure: l.measure, rate: l.vatRate == null ? '' : formatMoney(l.vatRate) })))
  }
  const reset = () => { setEditing(null); setLines([{ code: '', label: '', amount: '', measure: 'None', rate: '' }]) }
  const suggest = () => run(async () => {
    const found = await get<Suggestion[]>(`/vat/declarations/suggest?from=${from}&to=${to}`)
    setLines(ls => applySuggestions(ls, found, formatMoney))
    setInfo(found.length === 0 ? 'Kỳ này chưa có hóa đơn đã ghi sổ.' : 'Đã lấy số từ hóa đơn đã ghi sổ vào các ô còn trống. Nhập mã chỉ tiêu theo mẫu đang dùng và kiểm tra điều kiện khấu trừ trước khi lưu.')
  })
  useEffect(() => { load() }, [load])
  const upd = (i: number, p: Partial<LineDraft>) => setLines(ls => ls.map((l, j) => (j === i ? { ...l, ...p } : l)))
  const save = () => run(async () => {
    const parsed = lines.map(l => ({ ...l, a: parseMoney(l.amount) ?? (l.amount.trim() === '0' ? '0' : null) }))
    if (parsed.some(l => !l.code || l.a == null)) { setError(new Error('Mỗi chỉ tiêu cần mã và số tiền hợp lệ.')); return }
    await post('/vat/declarations', { periodFrom: from, periodTo: to, lines: parsed.map(l => ({ indicatorCode: l.code, label: l.label, declaredAmount: l.a, measure: l.measure, vatRate: optionalRate(l.rate) })), rowVersion: editing?.rowVersion ?? null })
    setInfo('Đã lưu bản nháp.'); reset(); await load()
  })
  return (
    <>
      <ErrorBox error={error} />
      {info && !error && <div className="msg ok">{info}</div>}
      <div className="panel">
        <p className="muted"><b>Dự thảo đối chiếu, chưa dùng để nộp.</b> Mã và tên chỉ tiêu do kế toán nhập theo mẫu tờ khai đang dùng; phần mềm không dựng mẫu tờ khai. Chỉ tiêu có “so với” sẽ được đối chiếu với sổ.</p>
        <div className="form-row">
          <label>Kỳ từ<input type="date" value={from} disabled={!!editing} onChange={e => setFrom(e.target.value)} /></label>
          <label>đến<input type="date" value={to} disabled={!!editing} onChange={e => setTo(e.target.value)} /></label>
          <button style={{ alignSelf: 'flex-end' }} disabled={busy} onClick={suggest}>Lấy số từ sổ</button>
          <button className="primary" style={{ alignSelf: 'flex-end' }} disabled={busy} onClick={save}>{editing ? 'Lưu bản nháp đang sửa' : 'Lưu bản nháp'}</button>
          {editing && <button style={{ alignSelf: 'flex-end' }} disabled={busy} onClick={reset}>Thôi sửa</button>}
        </div>
        <div className="scroll"><table className="grid">
          <thead><tr><th>Mã chỉ tiêu</th><th>Tên chỉ tiêu</th><th className="num">Số đã kê khai</th><th>So với</th><th className="num">Thuế suất</th><th /></tr></thead>
          <tbody>{lines.map((l, i) => <tr key={i}>
            <td><input aria-label="Mã chỉ tiêu" size={8} value={l.code} onChange={e => upd(i, { code: e.target.value })} /></td>
            <td><input aria-label="Tên chỉ tiêu" value={l.label} onChange={e => upd(i, { label: e.target.value })} /></td>
            <td><MoneyInput aria-label="Số đã kê khai" value={l.amount} onChange={e => upd(i, { amount: e.target.value })} /></td>
            <td><select aria-label="So với" value={l.measure} onChange={e => upd(i, { measure: e.target.value })}>{Object.entries(MEASURE_VI).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select></td>
            <td><QtyInput className="num" aria-label="Thuế suất" size={4} value={l.rate} placeholder="tất cả" onChange={e => upd(i, { rate: e.target.value })} /></td>
            <td><button aria-label="Xóa dòng" onClick={() => setLines(ls => ls.filter((_, j) => j !== i))}>✕</button></td></tr>)}</tbody>
        </table></div>
        <button style={{ marginTop: 8 }} onClick={() => setLines(ls => [...ls, { code: '', label: '', amount: '', measure: 'None', rate: '' }])}>+ Thêm chỉ tiêu</button>
      </div>
      <table className="grid">
        <thead><tr><th>Kỳ</th><th>Trạng thái</th><th>Chỉ tiêu</th><th /></tr></thead>
        <tbody>{list.map(d => <tr key={d.id}><td>{formatDate(d.periodFrom)} → {formatDate(d.periodTo)}</td><td>{d.status === 'Filed' ? `Đã ghi nhận nộp ngoài phần mềm (${d.filingReference})` : 'Nháp'}</td>
          <td style={{ whiteSpace: 'normal' }}>{d.lines.map(l => `${l.indicatorCode}: ${formatMoney(l.declaredAmount)}`).join('; ')}</td>
          <td>{d.status !== 'Filed' && <button disabled={busy} onClick={() => edit(d)}>Sửa</button>} {d.status !== 'Filed' && <button disabled={busy} onClick={async () => { const ref = await askText('Mã giao dịch / số tham chiếu nộp tờ khai:'); if (ref) run(async () => { await post(`/vat/declarations/${d.id}/filed`, { filingReference: ref, filedDate: today(), rowVersion: d.rowVersion }); await load() }) }}>Đánh dấu đã nộp</button>}</td></tr>)}</tbody>
      </table>
    </>
  )
}

interface OffsetPreview { periodStart: string; periodEnd: string; inputBalance: string; outputBalance: string; offsetAmount: string; netPayable: string; carryForward: string
  lines: { accountId: string; accountCode: string; side: string; amount: string; kind: string }[]; note: string
  inputAccounts: OffsetAccount[]; outputAccounts: OffsetAccount[]; apportionment: Apportionment; problems: string[]; fingerprint: string }
interface OffsetAccount { accountId: string; code: string; name: string }
type Span = 'month' | 'quarter' | 'year'

/** Danh sách tài khoản tham gia khấu trừ: bỏ bớt / thêm tài khoản; để trống thì dùng mặc định theo vai trò TK ở Thiết lập. */
function AccountPicks({ title, picked, onChange }: { title: string; picked: OffsetAccount[]; onChange: (list: OffsetAccount[]) => void }) {
  const { postable } = useCatalog()
  const add = (id: string) => {
    const a = postable.find(x => x.id === id)
    if (a && !picked.some(p => p.accountId === a.id)) onChange([...picked, { accountId: a.id, code: a.code, name: a.name }])
  }
  return (
    <div className="panel" style={{ maxWidth: 560 }}>
      <strong>{title}</strong>
      <div style={{ display: 'flex', flexWrap: 'wrap', gap: 6, margin: '6px 0' }}>
        {picked.length === 0 && <span className="muted">Chưa có (dùng mặc định theo vai trò TK)</span>}
        {picked.map(a => (
          <span key={a.accountId} className="year-chip" title={a.name}>{a.code}
            <button aria-label={`Bỏ ${a.code}`} style={{ border: 0, padding: '0 2px' }} onClick={() => onChange(picked.filter(p => p.accountId !== a.accountId))}>×</button></span>))}
      </div>
      <AccountSelect accounts={postable} value="" onChange={add} ariaLabel={`Thêm ${title}`} />
    </div>
  )
}

/** Khấu trừ thuế GTGT cuối kỳ: Nợ thuế đầu ra / Có thuế đầu vào, số tiền = phần nhỏ hơn của hai số dư lũy kế; phần thuế đầu vào dùng chung không được khấu trừ kết chuyển vào chi phí. Chỉ tạo chứng từ NHÁP. */
function Offset() {
  const [periods, setPeriods] = useState<Period[]>([])
  const [periodId, setPeriodId] = useState(() => navStore.intent?.periodId ?? '')
  const [data, setData] = useState<OffsetPreview | null>(null)
  const [range, setRange] = useState<{ from: string; to: string } | null>(null)   // khoảng của lần xem trước gần nhất: giữ khi đánh dấu xong làm cũ bản xem trước
  const [info, setInfo] = useState('')
  const [inputs, setInputs] = useState<OffsetAccount[]>([])
  const [outputs, setOutputs] = useState<OffsetAccount[]>([])
  const [span, setSpan] = useState<Span>('month')
  const quarterly = span === 'quarter', annual = span === 'year'
  const [company, setCompany] = useState<boolean | null>(null)   // kỳ kê khai đã khai cho công ty; null = chưa khai
  const { busy, error, run } = useAction()
  const ids = (l: OffsetAccount[]) => l.map(a => a.accountId)
  useEffect(() => { run(async () => { const f = await get<{ quarterly: boolean | null }>('/settings/vat-frequency'); setCompany(f.quarterly); setSpan(f.quarterly === true ? 'quarter' : 'month'); const list = await get<Period[]>('/periods'); setPeriods(list); const open = list.filter(p => p.status === 'Open'); if (open.length && !navStore.intent?.periodId) setPeriodId(open[0].id) }) }, [run])
  const view = () => run(async () => {
    setInfo('')
    const q = new URLSearchParams({ periodId, quarterly: String(quarterly), annual: String(annual) })
    if (inputs.length) q.set('inputAccounts', ids(inputs).join(','))
    if (outputs.length) q.set('outputAccounts', ids(outputs).join(','))
    const d = await get<OffsetPreview>(`/vat/offset?${q}`)
    setData(d)
    setRange({ from: d.apportionment.from, to: d.apportionment.to })
    if (!inputs.length) setInputs(d.inputAccounts)
    if (!outputs.length) setOutputs(d.outputAccounts)
  })
  const make = () => { if (data) void run(async () => {
    const v = await post<{ number: string }>('/vat/offset', offsetBody({ periodId, quarterly, annual, inputs: ids(inputs), outputs: ids(outputs), fingerprint: data.fingerprint }))
    setData(null)
    setInfo(`Đã tạo chứng từ nháp ${v.number}. Vào Tổng hợp & Tài chính → Chứng từ kế toán để gửi duyệt và ghi sổ.`)
  }, { exclusive: true }) }
  const sorted = [...periods].sort((a, b) => (a.startDate < b.startDate ? 1 : -1))
  const period = periods.find(p => p.id === periodId)
  const nothing = !data || data.offsetAmount === '0' && data.apportionment.nonDeductible === '0'
  return (
    <>
    <section className="panel">
      <h3>Khấu trừ thuế GTGT cuối kỳ</h3>
      <p className="muted">Chọn kỳ kê khai theo tháng hoặc theo quý (quý dương lịch; chứng từ ghi ngày cuối quý). Số thuế được khấu trừ = phần nhỏ hơn giữa số dư thuế GTGT đầu vào và đầu ra (lũy kế đến hết kỳ, gồm thuế đầu vào chuyển từ kỳ trước).
        Hạch toán: Nợ thuế GTGT đầu ra / Có thuế GTGT đầu vào. Thuế đầu vào dùng chung đã đánh dấu được phân bổ theo tỷ lệ doanh thu chịu thuế; phần không được khấu trừ ghi Nợ chi phí / Có thuế đầu vào trên cùng chứng từ.
        Quyết toán cả năm: chọn kỳ cuối năm tài chính, phần mềm tính lại tỷ lệ theo doanh thu cả năm và chỉ kết chuyển phần chênh so với các kỳ đã phân bổ. Chứng từ tạo ra là bản nháp, cần gửi duyệt và ghi sổ như mọi chứng từ.</p>
      <ErrorBox error={error} />
      {info && !error && <div className="msg ok">{info}</div>}
      <div className="form-row">
        <label>Kỳ kê khai <select value={span} onChange={e => { setSpan(e.target.value as Span); setData(null); setRange(null) }}><option value="month">Theo tháng</option><option value="quarter">Theo quý</option><option value="year">Quyết toán phân bổ cả năm</option></select></label>
        {!annual && company !== quarterly && <button disabled={busy} title="Cần quyền thiết lập. Bảng kiểm khóa sổ dùng kỳ kê khai này." onClick={() => run(async () => { await put('/settings/vat-frequency', { quarterly }); setCompany(quarterly) })}>
          {company == null ? 'Lưu làm kỳ kê khai của công ty' : `Đổi kỳ kê khai của công ty sang theo ${quarterly ? 'quý' : 'tháng'}`}</button>}
        <label>{quarterly ? 'Quý chứa tháng' : annual ? 'Kỳ cuối năm' : 'Kỳ kế toán'} <select value={periodId} onChange={e => { setPeriodId(e.target.value); setData(null); setRange(null) }}>
          {sorted.map(p => <option key={p.id} value={p.id}>{formatDate(p.startDate).slice(3)}{p.status === 'Locked' ? ' (đã khóa)' : ''}</option>)}</select></label>
        <button className={data ? '' : 'primary'} disabled={busy || !periodId} onClick={view}>Xem trước</button>
        <button className="primary" disabled={busy || nothing || (data?.problems.length ?? 0) > 0} title={data?.problems.length ? 'Xử lý các vấn đề nêu ở dưới rồi xem trước lại.' : undefined} onClick={make}>Tạo chứng từ khấu trừ</button>
      </div>
      <AccountPicks title="Tài khoản thuế GTGT đầu ra khấu trừ (bên Nợ)" picked={outputs} onChange={l => { setOutputs(l); setData(null) }} />
      <AccountPicks title="Tài khoản thuế GTGT đầu vào được khấu trừ (bên Có)" picked={inputs} onChange={l => { setInputs(l); setData(null) }} />
      {data && (
        <>
          {data.problems.length > 0 && <div className="msg error" role="alert">{data.problems.map((p, i) => <div key={i}>{p}</div>)}</div>}
          <table className="grid" style={{ maxWidth: 560 }}><tbody>
            <tr><td>Thuế GTGT đầu vào được khấu trừ (số dư)</td><td className="num">{formatMoney(data.inputBalance)}</td></tr>
            <tr><td>Thuế GTGT đầu ra (số dư)</td><td className="num">{formatMoney(data.outputBalance)}</td></tr>
            <tr><td><b>Số khấu trừ kỳ này</b></td><td className="num"><b>{formatMoney(data.offsetAmount)}</b></td></tr>
            <tr><td>Thuế GTGT còn phải nộp</td><td className="num">{formatMoney(data.netPayable)}</td></tr>
            <tr><td>Thuế đầu vào còn được khấu trừ chuyển kỳ sau</td><td className="num">{formatMoney(data.carryForward)}</td></tr>
          </tbody></table>
          <ApportionmentTable a={data.apportionment} />
          {data.lines.length > 0 && (
            <table className="grid" style={{ maxWidth: 560, marginTop: 10 }}>
              <thead><tr><th>Tài khoản</th><th>Nợ / Có</th><th className="num">Số tiền</th><th>Phần</th></tr></thead>
              <tbody>{data.lines.map((l, i) => <tr key={i}><td>{l.accountCode}</td><td>{l.side === 'Debit' ? 'Nợ' : 'Có'}</td><td className="num">{formatMoney(l.amount)}</td><td>{l.kind === 'NonDeductible' ? 'Không được khấu trừ' : 'Khấu trừ'}</td></tr>)}</tbody>
            </table>
          )}
          <p className="muted">{data.note}</p>
        </>
      )}
    </section>
    {period && <VatInputMarks key={`${period.id}|${span}|${range?.from ?? ''}`} from={range?.from ?? period.startDate} to={range?.to ?? period.endDate} onChanged={() => setData(null)} />}
    </>
  )
}
