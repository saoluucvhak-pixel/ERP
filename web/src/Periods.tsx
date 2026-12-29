import { useCallback, useEffect, useRef, useState } from 'react'
import { formatDate, formatMoney } from './money'
import { ApiError, get, post, type Period, type Voucher } from './api'
import { askConfirm, askText } from './ask'
import { DoneMsg, ErrorBox, Modal } from './common'
import { navStore } from './nav'
import { hasPermission } from './perms'
import { useAction } from './hooks'
import { doneOf, voucherLink, type DoneOf, type Info } from './done'
import { checkLinks, confirmationsOf } from './closecheck'
import { YearResultPanel } from './YearResult'
import type { YearResultRow } from './yearresults'
import { PeriodDependencies } from './PeriodDependencies'
import type { DependencyBoard } from './perioddeps'

interface CheckItem { code: string; severity: string; title: string; count: number; amount: string | null; detail: string; screen: string }
interface Checklist { periodId: string; from: string; to: string; periodNo: number; canLock: boolean; items: CheckItem[]; fingerprint: string }
interface PreviewLine { accountCode: string; accountName: string; side: string; amount: string; partnerName: string | null; description: string }
interface ClosingPreview { ruleSet: string; effectiveFrom: string; effectiveTo: string | null; lines: PreviewLine[]; total: string; voucherId: string | null; voucherNumber: string | null; voucherStatus: string | null; warning: string | null; productionPending: boolean }
const VOUCHER_VI: Record<string, string> = { Draft: 'nháp', Submitted: 'đã gửi duyệt', Approved: 'đã duyệt, chưa ghi sổ', Posted: 'đã ghi sổ' }
const SEV_VI: Record<string, string> = { Blocking: 'Lỗi chặn', Confirm: 'Cần xác nhận', CarryOver: 'Chuyển kỳ hợp lệ', Ok: 'Đạt' }
const SEV_COLOR: Record<string, string> = { Blocking: 'var(--danger)', Confirm: 'var(--warn, #b7791f)', CarryOver: 'var(--muted, #666)', Ok: 'var(--ok, #2f855a)' }

export function PeriodsView() {
  const [periods, setPeriods] = useState<Period[]>([])
  const [info, setInfo] = useState<Info>(null)
  const [check, setCheck] = useState<Checklist | null>(null)
  const [reasons, setReasons] = useState<Record<string, string>>({})
  const [deps, setDeps] = useState<DependencyBoard | null>(null)
  const [yearResults, setYearResults] = useState<YearResultRow[]>([])
  const [preview, setPreview] = useState<{ period: Period; data: ClosingPreview; production: boolean } | null>(null)
  const [asked] = useState(() => navStore.intent?.section === 'year-result')
  const [askedDeps] = useState(() => navStore.intent?.section === 'period-dependencies')
  const { busy, error, run } = useAction()
  const load = useCallback(() => run(async () => {
    const list = await get<Period[]>('/periods'); setPeriods(list); setYearResults(await get<YearResultRow[]>('/closing/year-result'))
    // Mở từ ô tìm "Thứ tự việc cuối kỳ": xem luôn kỳ đang mở sớm nhất.
    if (askedDeps && hasPermission('report.view')) { const open = list.find(p => p.status === 'Open') ?? list[list.length - 1]; if (open) setDeps(await get<DependencyBoard>(`/periods/${open.id}/dependencies`)) }
  }), [run, askedDeps])
  useEffect(() => { load() }, [load])
  // Bảng kiểm nằm trên danh sách kỳ: mở từ một kỳ ở dưới thì cuộn tới để người dùng thấy.
  const checkRef = useRef<HTMLDivElement>(null)
  useEffect(() => { if (check) checkRef.current?.scrollIntoView({ block: 'start' }) }, [check])

  const act = (fn: () => Promise<unknown>, msg: DoneOf) => run(async () => { const r = await fn(); setInfo(doneOf(msg, r)); await load() })

  const openCheck = (id: string) => run(async () => { setCheck(await get<Checklist>(`/periods/${id}/close-checklist`)); setReasons({}) })
  const openDeps = (id: string) => run(async () => setDeps(await get<DependencyBoard>(`/periods/${id}/dependencies`)))
  const openPreview = (period: Period, production = false) => run(async () => setPreview({ period, production, data: await get<ClosingPreview>(`/closing/preview?periodId=${period.id}&production=${production}`) }))
  const generate = (p: Period, production: boolean) => act(async () => { const v = await post<Voucher>('/closing/generate', { periodId: p.id, production }); setPreview(null); return v },
    (v: Voucher) => ({ text: `Đã tạo chứng từ ${production ? 'chuyển chi phí sản xuất' : 'kết chuyển'} ${v.number} (Nháp). Duyệt và ghi sổ ở màn hình Chứng từ${production ? ', rồi tính giá thành trước khi kết chuyển kết quả' : ''}.`, links: [voucherLink(v.id, v.number)] }))
  const lock = (c: Checklist) => act(async () => {
    await post(`/periods/${c.periodId}/lock-checked`, { confirmations: confirmationsOf(c.items, reasons).ready, fingerprint: c.fingerprint }); setCheck(null)
  }, `Đã khóa kỳ ${c.periodNo}.`)
  const missing = check ? confirmationsOf(check.items, reasons).missing : []

  return (
    <>
      <div className="toolbar"><h2>Kỳ kế toán, khóa sổ và kết chuyển</h2><button onClick={() => load()}>Tải lại</button>{hasPermission('report.view') && <button onClick={() => navStore.go?.('reconciliation')}>Đối chiếu dữ liệu</button>}</div>
      <ErrorBox error={error} />
      {!error && <DoneMsg done={info} />}
      <YearResultPanel rows={yearResults} asked={asked} busy={busy} error={error} onCreate={r => act(() => post<Voucher>('/closing/year-result', { fiscalYearId: r.fiscalYearId, fingerprint: r.fingerprint }),
        (v: Voucher) => ({ text: `Đã tạo chứng từ chuyển lãi, lỗ năm trước ${v.number} (Nháp). Gửi duyệt và ghi sổ ở màn hình Chứng từ.`, links: [voucherLink(v.id, v.number)] }))} />
      {hasPermission('report.view') && <section data-section="period-dependencies" aria-label="Thứ tự việc cuối kỳ">
        {deps ? <PeriodDependencies board={deps} onClose={() => setDeps(null)} />
          : <p className="muted">Thứ tự việc cuối kỳ: bấm "Thứ tự việc cuối kỳ" ở dòng của kỳ để xem bước nào chưa chạy hoặc phải chạy lại.</p>}
      </section>}
      {check && (
        <div className="panel" ref={checkRef} style={{ scrollMarginTop: 100 }}>
          <div className="toolbar"><strong>Bảng kiểm đóng kỳ {check.periodNo}</strong>
            <span style={{ color: check.canLock ? 'var(--ok, #2f855a)' : 'var(--danger)' }}>{check.canLock ? (missing.length ? `Không có lỗi chặn. Còn ${missing.length} mục cần ghi lý do trước khi khóa.` : 'Đủ điều kiện khóa sổ.') : 'Còn lỗi chặn, chưa khóa được.'}</span>
            <button className="primary" disabled={busy || !check.canLock || missing.length > 0} onClick={() => lock(check)}>Khóa sổ kỳ {check.periodNo}</button>
            <button disabled={busy} onClick={() => openCheck(check.periodId)}>Kiểm tra lại</button>
            {hasPermission('report.view') && <button onClick={() => navStore.go?.('reconciliation', undefined, { periodId: check.periodId })}>Đối chiếu dữ liệu kỳ {check.periodNo}</button>}
            <button onClick={() => setCheck(null)}>Đóng</button></div>
          <div className="scroll"><table className="grid">
            <thead><tr><th>Mức</th><th>Mục kiểm</th><th className="num">Số</th><th className="num">Giá trị</th><th>Chi tiết</th><th /></tr></thead>
            <tbody>{[...check.items].sort((a, b) => ['Blocking', 'Confirm', 'CarryOver', 'Ok'].indexOf(a.severity) - ['Blocking', 'Confirm', 'CarryOver', 'Ok'].indexOf(b.severity)).map(i => (
              <tr key={i.code}><td style={{ color: SEV_COLOR[i.severity], fontWeight: 600 }}>{SEV_VI[i.severity] ?? i.severity}</td><td style={{ whiteSpace: 'normal' }}>{i.title}</td>
                <td className="num">{i.count}</td><td className="num">{i.amount != null ? formatMoney(i.amount) : ''}</td><td style={{ whiteSpace: 'normal', minWidth: 260 }}>{i.detail}
                  {i.severity === 'Confirm' && <input style={{ display: 'block', width: '100%', marginTop: 4 }} aria-label={`Lý do vẫn khóa: ${i.title}`} placeholder="Lý do vẫn khóa sổ khi mục này còn mở" maxLength={500}
                    value={reasons[i.code] ?? ''} onChange={e => setReasons({ ...reasons, [i.code]: e.target.value })} />}</td>
                <td>{i.code === 'CLOSING_VOUCHER' && i.severity !== 'Ok' && <button disabled={busy} onClick={() => { const p = periods.find(x => x.id === check.periodId); if (p) openPreview(p) }}>Xem trước kết chuyển</button>}
                  {i.severity !== 'Ok' && checkLinks(i.code, i.screen, { id: check.periodId, startDate: check.from, endDate: check.to }).map(l => <button key={l.label} onClick={() => navStore.go?.(l.screen, l.kind, l.intent)}>{l.label}</button>)}</td></tr>))}
            </tbody>
          </table></div>
        </div>)}
      <table className="grid">
        <thead><tr><th>Kỳ</th><th>Từ</th><th>Đến</th><th>Trạng thái</th><th>Thao tác</th></tr></thead>
        <tbody>{periods.map(p => (
          <tr key={p.id}>
            <td>{p.periodNo}</td><td>{formatDate(p.startDate)}</td><td>{formatDate(p.endDate)}</td>
            <td><span className={`badge ${p.status}`}>{p.status === 'Open' ? 'Mở' : 'Đã khóa'}</span></td>
            <td style={{ display: 'flex', gap: 6 }}>
              {hasPermission('report.view') && <button disabled={busy} onClick={() => openDeps(p.id)}>Thứ tự việc cuối kỳ</button>}
              {p.status === 'Open' && <>
                <button disabled={busy} onClick={() => openPreview(p)}>Xem trước kết chuyển</button>
                <button disabled={busy} onClick={() => openCheck(p.id)}>Bảng kiểm và khóa sổ</button>
              </>}
              {p.status === 'Locked' && <button disabled={busy} onClick={async () => {
                const reason = await askText('Lý do mở lại kỳ (bắt buộc, được ghi nhật ký):')
                if (!reason) return
                const done = `Đã mở lại kỳ ${p.periodNo}.`
                act(async () => {
                  try { await post(`/periods/${p.id}/reopen`, { reason }) }
                  catch (e) {
                    // Kỳ thuộc báo cáo đã phát hành: chỉ mở khi người dùng xác nhận đã biết phải phát hành bản thay thế.
                    if (!(e instanceof ApiError) || e.code !== 'STATEMENTS_ISSUED') throw e
                    if (!await askConfirm(`Mở lại kỳ ${p.periodNo} đã có báo cáo phát hành?`, e.message, 'Vẫn mở lại', true)) throw new Error('Chưa mở lại kỳ.')
                    await post(`/periods/${p.id}/reopen`, { reason, acknowledgeIssued: true })
                  }
                }, done)
              }}>Mở lại</button>}
            </td>
          </tr>))}
          {periods.length === 0 && !busy && !error && <tr><td colSpan={5} className="muted">Chưa có kỳ kế toán. Mở năm tài chính ở Thiết lập → Năm tài chính. <button onClick={() => navStore.go?.('setup', undefined, { setupTab: 'years' })}>Mở năm tài chính</button></td></tr>}
        </tbody>
      </table>
      {preview && <Modal quick title={`${preview.production ? 'Chuyển chi phí sản xuất' : 'Kết chuyển'} kỳ ${preview.period.periodNo} (đến ${formatDate(preview.period.endDate)})`} busy={busy} onClose={() => setPreview(null)}
        footer={<><button onClick={() => setPreview(null)}>Đóng</button>
          {preview.data.productionPending && <button disabled={busy} onClick={() => openPreview(preview.period, true)}>Chuyển chi phí sản xuất</button>}
          {preview.data.voucherId == null && <button className="primary" disabled={busy || preview.data.lines.length === 0} onClick={() => generate(preview.period, preview.production)}>{preview.production ? 'Tạo bút toán chuyển chi phí' : 'Tạo bút toán kết chuyển'}</button>}</>}>
        <ErrorBox error={error} />
        <p>Quy tắc: <b>{preview.data.ruleSet}</b>, hiệu lực từ {formatDate(preview.data.effectiveFrom)}{preview.data.effectiveTo ? ` đến ${formatDate(preview.data.effectiveTo)}` : ''}. Số dư lấy từ chứng từ đã ghi sổ đến hết kỳ.</p>
        {preview.data.voucherId && <p>Kỳ này đã có chứng từ {preview.production ? 'chuyển chi phí sản xuất' : 'kết chuyển'} {preview.data.voucherNumber} ({VOUCHER_VI[preview.data.voucherStatus ?? ''] ?? preview.data.voucherStatus}).{' '}
          <button onClick={() => navStore.go?.('vouchers', undefined, { open: { type: 'voucher', id: preview.data.voucherId! } })}>Mở {preview.data.voucherNumber}</button>
          {preview.data.lines.length > 0 && preview.data.voucherStatus === 'Posted' ? ' Các dòng dưới đây là số dư phát sinh thêm sau khi kết chuyển: đảo chứng từ cũ rồi kết chuyển lại.' : ''}</p>}
        {preview.data.warning && <p className="msg error">{preview.data.warning}</p>}
        {preview.data.lines.length === 0 ? <p className="muted">Không còn số dư cần kết chuyển.</p> :
          <table className="grid"><thead><tr><th>Tài khoản</th><th>Nội dung</th><th className="num">Nợ</th><th className="num">Có</th></tr></thead>
            <tbody>{preview.data.lines.map((l, n) => <tr key={n}><td>{l.accountCode} {l.accountName}{l.partnerName ? ` (${l.partnerName})` : ''}</td><td>{l.description}</td>
              <td className="num">{l.side === 'D' ? formatMoney(l.amount) : ''}</td><td className="num">{l.side === 'C' ? formatMoney(l.amount) : ''}</td></tr>)}</tbody>
            <tfoot><tr><th colSpan={2}>Cộng</th><th className="num">{formatMoney(preview.data.total)}</th><th className="num">{formatMoney(preview.data.total)}</th></tr></tfoot></table>}
      </Modal>}
    </>
  )
}
