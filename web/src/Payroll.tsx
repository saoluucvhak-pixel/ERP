import { useCallback, useEffect, useRef, useState } from 'react'
import { ApiError, get, post, postRaw } from './api'
import { askForm, askText } from './ask'
import { AccountSelect, ErrorBox, ExportButton, FlowStrip, DoneMsg } from './common'
import { STATUS_VI } from './labels'
import { useAction, useCatalog } from './hooks'
import type { Info } from './done'
import { addMoney, formatDate, formatMoney, today } from './money'
import { useFresh } from './fresh'
import { who } from './approval'
import { FormButtons } from './FormPrint'
import { usePermission } from './perms'
import { loadFormPrint } from './printdata'
import { contributionForm, payrollAllocationForm, type PayrollPrint, type PayrollTotalsPrint } from './voucherform'
import { loadPayroll } from './recordload'
import { RecordEditor } from './FormRecordEditor'
import type { FormSetup } from './recordinput'
import type { RecordView } from './recordforms'
import { confirmLeave } from './unsaved'
import { useDraftGuard, useUnsavedGuard } from './unsaved'

interface Totals { employees: number; gross: string; socialInsurance: string; healthInsurance: string; unemploymentInsurance: string; personalIncomeTax: string; otherDeduction: string; net: string; employerContributions: string }
interface ImportResult {
  packageId: string; sourceId: string; sourceVersion: string; mode: string; outcome: 'VALID' | 'CREATED' | 'DUPLICATE' | 'CONFLICT' | 'VERSION_USED' | 'INVALID'
  totals: Totals | null; voucherNumber: string | null; errors: { code: string; message: string; line: number | null }[]
}
interface Sheet { id: string; sourceId: string; sourceVersion: string; periodFrom: string; periodTo: string; postingDate: string; description: string; voucherNumber: string; voucherStatus: string; employees: number; gross: string; net: string }
interface SummaryRow { employeeId: string; employeeCode: string; employeeName: string; gross: string; socialInsurance: string; healthInsurance: string; unemploymentInsurance: string; personalIncomeTax: string; otherDeduction: string; net: string; employerContributions: string }

const OUTCOME_VI: Record<ImportResult['outcome'], string> = {
  VALID: 'Hợp lệ (xem trước — chưa ghi gì)', CREATED: 'Đã nhập, lập chứng từ nháp', DUPLICATE: 'Đã nhập phiên bản này trước đây',
  CONFLICT: 'Xung đột: phiên bản khác đang có hiệu lực', VERSION_USED: 'Phiên bản này đã dùng — cần tăng số phiên bản', INVALID: 'Không hợp lệ — không ghi gì',
}

/** Số tổng của một bảng lương, không có tên người. */
const totals = (id: string) => get<PayrollTotalsPrint>(`/voucher-forms/payroll/${id}`)

export function PayrollView() {
  const [from, setFrom] = useState(today().slice(0, 8) + '01')
  const [to, setTo] = useState(today())
  const [file, setFile] = useState<{ name: string; text: string } | null>(null)
  const [result, setResult] = useState<ImportResult | null>(null)
  const fileSeq = useRef(0)
  const { value: view, ready, load: fetchView } = useFresh<{ sheets: Sheet[]; summary: SummaryRow[] | null }>(`${from}|${to}`)
  const sheets = view?.sheets ?? [], summary = view?.summary ?? [], summaryDenied = view !== null && view.summary === null
  const [unpaid, setUnpaid] = useState(0)
  const { busy, error, run } = useAction()
  const seesPay = usePermission('sensitive.view')
  useUnsavedGuard(!!file && result?.outcome !== 'CREATED' && result?.outcome !== 'DUPLICATE')   // đã chọn tệp nhưng chưa nhập

  const load = useCallback(() => run(() => fetchView(async () => ({
    sheets: await get<Sheet[]>(`/payroll/sheets?from=${from}&to=${to}`),
    // Lương từng người cần quyền xem thông tin nhạy cảm; thiếu quyền thì vẫn xem được tổng hợp theo phiếu, bảng từng người để trống.
    summary: await get<SummaryRow[]>(`/payroll/summary?from=${from}&to=${to}`).catch(e => { if (e instanceof ApiError && e.status === 403) return null; throw e }),
  }))), [run, fetchView, from, to])
  useEffect(() => { load() }, [load])

  // Phần chi tiết của mẫu 01-LĐTL gắn với một bảng lương đã nhận.
  const [detail, setDetail] = useState<{ key: string; setup: FormSetup; record: RecordView | null; sheet: { id: string; date: string; people: PayrollPrint['lines'] } } | null>(null), [detailInfo, setDetailInfo] = useState<Info>(null)
  const canImport = usePermission('data.import')
  const openDetail = async (s: Pick<Sheet, 'id' | 'postingDate'>) => {
    if (detail && !await confirmLeave()) return
    await run(async () => {
      const [setup, pay, { record }] = await Promise.all([get<FormSetup>('/form-records/catalog?area=sheet'), get<PayrollPrint>(`/payroll/sheets/${s.id}`), get<{ record: RecordView | null }>(`/form-records/by-sheet/${s.id}`)])
      setDetailInfo(null); setDetail({ key: `${s.id}|${record?.row.rowVersion ?? 0}`, setup, record, sheet: { id: s.id, date: s.postingDate, people: pay.lines } })
    })
  }
  const voidDetail = async (r: RecordView) => {
    const reason = await askText(`Lý do hủy ${r.row.number}:`)
    if (reason) await run(async () => { await post(`/form-records/${r.row.id}/void`, { reason, rowVersion: r.row.rowVersion }); setDetail(null); setDetailInfo(`Đã hủy phần chi tiết ${r.row.number}. Bấm Chi tiết 01-LĐTL để lập lại.`) })
  }

  const send = (commit: boolean) => run(async () => {
    if (!file) throw new Error('Chọn file bảng lương (JSON).')
    const mine = fileSeq.current
    const r = await postRaw<ImportResult>(`/payroll/import?commit=${commit}`, file.text)
    if (mine === fileSeq.current) setResult(r)   // đã chọn tệp khác trong lúc kiểm tra: không gán kết quả của tệp cũ
    if (commit) await load()
  })

  return (
    <>
      <div className="toolbar">
        <h2>Lương — nhận bảng lương từ phần mềm tính lương</h2>
        <label>Từ <input type="date" value={from} onChange={e => setFrom(e.target.value)} /></label>
        <label>Đến <input type="date" value={to} onChange={e => setTo(e.target.value)} /></label>
        <button onClick={() => load()}>Tải lại</button>
      </div>
      <p className="muted">File JSON theo schema payroll 1.0, có chữ ký của phần mềm lương. Màn này chỉ nhận số đã tính (muốn tính lương trên phần mềm thì dùng Lập bảng lương): kiểm tra lương gộp − khấu trừ = thực lĩnh, nhân viên có trong danh mục, rồi lập chứng từ nháp theo tài khoản đã khai cho từng vai trò lương.</p>
      <ErrorBox error={error} />

      <section className="panel">
        <div className="form-row">
          <label>File bảng lương <input type="file" accept=".json,application/json" onChange={async e => {
            const f = e.target.files?.[0]; const mine = ++fileSeq.current
            setResult(null); setFile(null)   // chưa đọc xong tệp mới thì không còn nội dung tệp cũ để gửi
            const text = await f?.text()
            if (f && text !== undefined && mine === fileSeq.current) setFile({ name: f.name, text })
          }} /></label>
          <button disabled={busy || !file} onClick={() => send(false)}>Kiểm tra (xem trước)</button>
          <button className="primary" disabled={busy || result?.outcome !== 'VALID'} onClick={() => send(true)}>Nhập và lập chứng từ nháp</button>
        </div>
        {result && (
          <div className={`msg ${result.outcome === 'VALID' || result.outcome === 'CREATED' ? 'ok' : 'error'}`}>
            <strong>{OUTCOME_VI[result.outcome]}</strong> — bảng lương {result.sourceId} phiên bản {result.sourceVersion}
            {result.voucherNumber && <> · chứng từ {result.voucherNumber}{result.outcome === 'CREATED' && ' (gửi duyệt và ghi sổ ở màn hình Chứng từ)'}</>}
            {result.totals && <div>{result.totals.employees} nhân viên · lương gộp {formatMoney(result.totals.gross)} · thuế TNCN {formatMoney(result.totals.personalIncomeTax)} · thực lĩnh {formatMoney(result.totals.net)} · DN đóng {formatMoney(result.totals.employerContributions)}</div>}
            {result.errors.length > 0 && <ul>{result.errors.map((e, i) => <li key={i}>{e.line ? `Dòng ${e.line}: ` : ''}{e.code}: {e.message}</li>)}</ul>}
          </div>
        )}
      </section>

      <section className="panel" data-section="sheets">
        <h3>Bảng lương đã nhận</h3>
        <div className="scroll"><table className="grid"><thead><tr><th>Bảng lương</th><th>Phiên bản</th><th>Kỳ</th><th>Ngày hạch toán</th><th>Chứng từ</th><th>Trạng thái</th><th className="num">Số NV</th><th className="num">Lương gộp</th><th className="num">Thực lĩnh</th><th /></tr></thead>
          <tbody>{sheets.map(s => <tr key={s.id}><td title={s.description}>{s.sourceId}</td><td>{s.sourceVersion}</td><td>{formatDate(s.periodFrom)} – {formatDate(s.periodTo)}</td><td>{formatDate(s.postingDate)}</td>
            <td>{s.voucherNumber}</td><td>{STATUS_VI[s.voucherStatus] ?? s.voucherStatus}</td><td className="num">{s.employees}</td><td className="num">{formatMoney(s.gross)}</td><td className="num">{formatMoney(s.net)}</td>
            <td>{seesPay && <FormButtons sensitive label={`Bảng thanh toán tiền lương ${s.sourceId}`} fileName={`Bang_luong_${s.sourceId}`} load={() => loadPayroll(s.id)} />}
              {seesPay && <button disabled={busy} title="Hệ số, công, sản phẩm, phụ cấp, tạm ứng kỳ I của mẫu 01-LĐTL" onClick={() => openDetail(s)}>Chi tiết 01-LĐTL</button>}
              <FormButtons printLabel="In bảng kê trích nộp" excelLabel="Excel trích nộp" label={`Bảng kê trích nộp theo lương ${s.sourceId}`} fileName={`Trich_nop_${s.sourceId}`} load={async () => { const [t, data] = await Promise.all([totals(s.id), loadFormPrint('07-LĐTL', s.postingDate)]); return { data, form: contributionForm(t, data) } }} />
              <FormButtons printLabel="In bảng phân bổ lương" excelLabel="Excel phân bổ lương" label={`Bảng phân bổ tiền lương ${s.sourceId}`} fileName={`Phan_bo_luong_${s.sourceId}`} load={async () => { const [t, data] = await Promise.all([totals(s.id), loadFormPrint('08-LĐTL', s.postingDate)]); return { data, form: payrollAllocationForm(t, data) } }} /></td></tr>)}
            {sheets.length === 0 && <tr><td colSpan={10} className="muted">Chưa có bảng lương trong khoảng ngày.</td></tr>}</tbody></table></div>
        <DoneMsg done={detailInfo} />
      </section>
      {detail && <><RecordEditor key={detail.key} def={detail.setup.forms[0]} setup={detail.setup} record={detail.record ?? undefined} sheet={detail.sheet} onChanged={(m, _, close) => { setDetailInfo(m); if (close) setDetail(null) }} onClose={async () => { if (await confirmLeave()) setDetail(null) }} />
        {detail.record && canImport && <p><button disabled={busy} onClick={() => voidDetail(detail.record!)}>Hủy phần chi tiết {detail.record.row.number} để lập lại</button></p>}</>}

      <FlowStrip steps={[
        { label: 'Nhận bảng lương từ phần mềm lương (JSON có chữ ký)', journal: false },
        { label: 'Kiểm tra gói, nhân viên, lương gộp − khấu trừ = thực lĩnh', journal: false },
        { label: 'Chứng từ lương (Nợ chi phí / Có phải trả người lao động, BHXH, thuế)', journal: true, screen: 'vouchers', count: `${sheets.filter(x => x.voucherStatus === 'Draft').length} chứng từ nháp chờ ghi sổ` },
        { label: 'Hàng chờ trả lương → lệnh thanh toán lương Nháp', journal: false, count: `${unpaid} khoản chưa có lệnh` },
        { label: 'Ngân hàng chi', journal: true, screen: 'bank' },
      ]} />
      <PayrollPayable onCount={setUnpaid} />
      <ExchangeKeys />

      <section className="panel" data-section="summary">
        <div className="toolbar"><h3>Tổng hợp theo nhân viên (chỉ bảng lương đã ghi sổ)</h3>
          {summaryDenied && <span className="muted">Bạn không có quyền xem lương từng người (cần quyền thông tin nhạy cảm); vẫn xem được tổng hợp theo bảng lương ở trên.</span>}
          <ExportButton disabled={!ready} fileName={'Tong_hop_luong_' + from + '_' + to} sheet="Tổng hợp lương" sensitive title="Tổng hợp lương theo nhân viên" subtitle={`Từ ngày ${formatDate(from)} đến ngày ${formatDate(to)}`} columns={[{ header: 'Mã' }, { header: 'Họ tên', width: 28 },
            ...['Lương gộp', 'BHXH', 'BHYT', 'BHTN', 'Thuế TNCN', 'Khấu trừ khác', 'Thực lĩnh', 'DN đóng'].map(h => ({ header: h, numeric: true }))]}
            rows={summary.map(r => [r.employeeCode, r.employeeName, r.gross, r.socialInsurance, r.healthInsurance, r.unemploymentInsurance, r.personalIncomeTax, r.otherDeduction, r.net, r.employerContributions])} /></div>
        <div className="scroll"><table className="grid"><thead><tr><th>Mã</th><th>Họ tên</th><th className="num">Lương gộp</th><th className="num">BHXH</th><th className="num">BHYT</th><th className="num">BHTN</th>
          <th className="num">Thuế TNCN</th><th className="num">Khấu trừ khác</th><th className="num">Thực lĩnh</th><th className="num">DN đóng</th></tr></thead>
          <tbody>{summary.map(r => <tr key={r.employeeId}><td>{r.employeeCode}</td><td>{r.employeeName}</td>
            {[r.gross, r.socialInsurance, r.healthInsurance, r.unemploymentInsurance, r.personalIncomeTax, r.otherDeduction, r.net, r.employerContributions].map((v, i) => <td key={i} className="num">{formatMoney(v)}</td>)}</tr>)}</tbody></table></div>
      </section>
    </>
  )
}

interface PayableRow { journalLineId: string; voucherNumber: string; postingDate: string; employeeCode: string; employeeName: string; net: string; open: string; description: string | null; paymentOrderNumber: string | null; paymentOrderStatus: string | null }
const ORDER_STATUS_VI: Record<string, string> = { Created: 'Chờ duyệt', Approved: 'Đã duyệt', SentToBank: 'Đã gửi ngân hàng', ExecutedByBank: 'NH đã chi', Posted: 'Đã ghi sổ', Reconciled: 'Đã đối chiếu' }

/** Bàn giao từ nhân sự – lương sang thanh toán: phải trả người lao động còn nợ → lệnh thanh toán lương Nháp (người khác duyệt ở màn Ngân hàng). */
function PayrollPayable({ onCount }: { onCount?: (n: number) => void }) {
  const { accounts } = useCatalog()
  const [rows, setRows] = useState<PayableRow[]>([])
  const [pick, setPick] = useState<Set<string>>(new Set())
  const [bank, setBank] = useState('')
  const [info, setInfo] = useState<Info>(null)
  const { busy, error, run } = useAction()
  const asOf = today()
  const load = useCallback(() => run(async () => { const r = await get<PayableRow[]>(`/cycles/finance/payroll-payable?asOf=${asOf}`); setRows(r); onCount?.(r.filter(x => !x.paymentOrderNumber).length) }), [run, asOf, onCount])
  useEffect(() => { load() }, [load])
  const free = rows.filter(r => !r.paymentOrderNumber)
  const chosen = free.filter(r => pick.has(r.journalLineId))   // chỉ các khoản đang hiện và còn tự do; khoản đã có lệnh ở máy khác bị loại khi tải lại
  useUnsavedGuard(chosen.length > 0)
  // Chọn hết chỉ khi mọi ID còn tự do đều đang được chọn (không so số lượng: danh sách có thể đã đổi người).
  const allPicked = free.length > 0 && free.every(r => pick.has(r.journalLineId))
  return (
    <section className="panel" data-section="queue">
      <h3>Hàng chờ trả lương <span className="muted">· phải trả người lao động còn nợ sau khi ghi sổ phiếu lương (cần ánh xạ vai trò TK PAYROLL_PAYABLE)</span></h3>
      <ErrorBox error={error} />
      <DoneMsg done={info} />
      <div className="scroll"><table className="grid"><thead><tr><th /><th>Nhân viên</th><th>Chứng từ</th><th>Ngày</th><th className="num">Còn phải trả</th><th>Lệnh thanh toán</th></tr></thead>
        <tbody>{rows.map(r => <tr key={r.journalLineId}>
          <td><input type="checkbox" aria-label={`Chọn ${r.employeeCode}`} disabled={!!r.paymentOrderNumber} checked={pick.has(r.journalLineId)}
            onChange={e => setPick(v => { const n = new Set(v); if (e.target.checked) n.add(r.journalLineId); else n.delete(r.journalLineId); return n })} /></td>
          <td>{r.employeeCode} – {r.employeeName}</td><td>{r.voucherNumber}</td><td>{formatDate(r.postingDate)}</td><td className="num">{formatMoney(r.open)}</td>
          <td>{r.paymentOrderNumber ? `${r.paymentOrderNumber} (${ORDER_STATUS_VI[r.paymentOrderStatus ?? ''] ?? r.paymentOrderStatus})` : '—'}</td></tr>)}
          {rows.length === 0 && <tr><td colSpan={6} className="muted">Không có khoản phải trả lương nào đang mở.</td></tr>}</tbody></table></div>
      {free.length > 0 && <div className="toolbar">
        <button onClick={() => setPick(allPicked ? new Set() : new Set(free.map(r => r.journalLineId)))}>{allPicked ? 'Bỏ chọn hết' : 'Chọn hết'}</button>
        <label>Tài khoản ngân hàng chi<AccountSelect accounts={accounts} value={bank} onChange={setBank} filter={a => a.cashKind === 'Bank'} ariaLabel="Tài khoản ngân hàng chi lương" /></label>
        <button className="primary" disabled={busy || !bank || chosen.length === 0} onClick={() => run(async () => {
          const created = await post<{ id: string; number: string }[]>('/cycles/finance/payroll-payable/orders', { bankAccountId: bank, journalLineIds: chosen.map(r => r.journalLineId), asOf, expected: Object.fromEntries(chosen.map(r => [r.journalLineId, r.open])) })
            .catch(async e => { await load(); throw e })   // số đã đổi: nạp lại để xem và xác nhận số mới, không tự thay
          setPick(new Set()); setInfo({ text: `Đã lập ${created.length} lệnh thanh toán lương nháp (${created.map(o => o.number).join(', ')}); ${who()} duyệt ở màn Ngân hàng.`,
            links: [{ label: `Mở ${created.length} lệnh vừa lập`, screen: 'bank', intent: { tab: 'orders', list: { ids: created.map(o => o.id) } } }] }); await load()
        })}>Lập lệnh thanh toán lương ({chosen.length}) · {formatMoney(addMoney(chosen.map(r => r.open)))}</button></div>}
    </section>
  )
}

interface KeyRow { id: string; sourceSystem: string; keyId: string; isActive: boolean; exposed?: boolean }

/** HMAC keys of systems allowed to send packages. Hidden for users without config.manage. */
function ExchangeKeys() {
  const [keys, setKeys] = useState<KeyRow[] | null>(null)
  const [source, setSource] = useState('')
  const [keyId, setKeyId] = useState('')
  const [issued, setIssued] = useState<{ sourceSystem: string; keyId: string; secretBase64: string } | null>(null)
  const { busy, error, run } = useAction()
  const [, markSaved] = useDraftGuard([source, keyId])
  const load = useCallback(() => get<KeyRow[]>('/exchange/keys').then(setKeys).catch(() => setKeys(null)), [])
  useEffect(() => { load() }, [load])
  if (keys === null) return null
  return (
    <section className="panel">
      <h3>Khóa trao đổi dữ liệu (phần mềm lương, hệ thống khác gửi gói JSON)</h3>
      <ErrorBox error={error} />
      {issued && <div className="msg ok">Khóa bí mật của {issued.sourceSystem}/{issued.keyId} — <strong>chỉ hiển thị một lần</strong>, cấu hình ngay vào hệ thống gửi:
        <div><code style={{ userSelect: 'all' }}>{issued.secretBase64}</code></div></div>}
      <div className="form-row">
        <label>Mã hệ thống nguồn <input value={source} onChange={e => setSource(e.target.value.toUpperCase())} placeholder="VD: HRM" /></label>
        <label>Mã khóa <input value={keyId} onChange={e => setKeyId(e.target.value)} placeholder="VD: 2026-01" /></label>
        <button disabled={busy || !source || !keyId} onClick={() => run(async () => {
          setIssued(await post('/exchange/keys', { sourceSystem: source, keyId })); setKeyId(''); markSaved([source, '']); await load()
        })}>Tạo khóa</button>
      </div>
      {keys.some(k => k.exposed) && <div className="msg error">Có khóa đang dùng mà bí mật đã bị lộ (lưu nhầm vào dữ liệu chống gửi trùng ở bản cũ). Bấm <strong>Cấp lại</strong> cho từng khóa,
        rồi cấu hình bí mật mới vào hệ thống gửi; gói ký bằng khóa cũ sẽ bị từ chối ngay khi cấp lại.</div>}
      <table className="grid"><thead><tr><th>Hệ thống</th><th>Mã khóa</th><th>Trạng thái</th><th /></tr></thead>
        <tbody>{keys.map(k => <tr key={k.id}><td>{k.sourceSystem}</td><td>{k.keyId}</td>
          <td>{k.isActive ? (k.exposed ? <span className="badge Locked">Đang dùng — đã lộ, cần cấp lại</span> : 'Đang dùng') : 'Ngừng dùng'}</td>
          <td>{k.isActive && <>
            <button disabled={busy} className={k.exposed ? 'primary' : undefined} onClick={async () => {
              const a = await askForm({ title: `Cấp lại khóa cho ${k.sourceSystem}`, fields: [
                { key: 'keyId', label: 'Mã khóa mới', check: v => (v === k.keyId ? `Phải khác mã đang dùng "${k.keyId}".` : null) }, { key: 'reason', label: 'Lý do cấp lại khóa', initial: k.exposed ? 'Bí mật bị lộ (SEC-01)' : '' }] })
              if (a) run(async () => { setIssued(await post(`/exchange/keys/${k.id}/rotate`, { keyId: a.keyId, reason: a.reason })); await load() })
            }}>Cấp lại</button>
            <button disabled={busy} onClick={async () => { const reason = await askText('Lý do ngừng dùng khóa:'); if (reason) run(async () => { await post(`/exchange/keys/${k.id}/deactivate`, { reason }); await load() }) }}>Ngừng dùng</button>
          </>}</td></tr>)}</tbody></table>
    </section>
  )
}