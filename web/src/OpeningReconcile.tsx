import { useCallback, useEffect, useRef, useState } from 'react'
import { get } from './api'
import { ErrorBox, ExportButton } from './common'
import { useAction } from './hooks'
import { formatDate, formatMoney } from './money'
import { navStore } from './nav'
import { STATE_COLOR, STATE_VI } from './openingbatch'
import { ACTION_NEEDS, missingText } from './openingaccess'
import { hasPermission, usePermission } from './perms'
import { DETAIL_COLUMNS, STATUS_COLOR, STATUS_VI, detailRows, gaps, goTo, openingFull, type ReconcileItem } from './reconcile'

interface OpeningVoucher { id: string; number: string; postingDate: string; status: string; debit: string }
interface OpeningBatchInfo { id: string; code: string; version: number; status: string; noOpening: boolean; noOpeningReason: string | null; checkedAt: string | null }
interface OpeningReport { cutoff: string | null; currency: string; openingVouchers: OpeningVoucher[]; matched: number; warnings: number; differences: number; items: ReconcileItem[]; state: string; batch: OpeningBatchInfo | null }
const VOUCHER_STATUS: Record<string, string> = { Draft: 'Nháp', Submitted: 'Chờ duyệt', Approved: 'Đã duyệt', Posted: 'Đã ghi sổ', Reversed: 'Đã đảo' }

/**
 * Đối chiếu số dư ban đầu tại ngày cắt: cùng ngày, cùng công ty, cùng đơn vị tiền; sổ cái đầu kỳ so với công nợ, ngoại tệ, kho, tài sản, trả trước, tạm ứng, vay, quỹ;
 * tài khoản trung gian của tồn kho đầu kỳ về 0. Chỉ đọc: mỗi dòng nêu nguyên nhân và nút mở đúng nơi sửa.
 */
export function OpeningReconcile() {
  const [cutoff, setCutoff] = useState('')
  const [data, setData] = useState<OpeningReport | null>(null)
  const [open, setOpen] = useState<string | null>(null)
  const { busy, error, run } = useAction()
  // Chỉ nhận phản hồi của lần hỏi mới nhất; hỏi lỗi thì bỏ kết quả cũ để không xuất nhầm báo cáo của ngày cắt khác.
  const asked = useRef(0)
  const load = useCallback((day: string) => {
    const query = day ? `?cutoff=${day}` : '', n = ++asked.current
    return run(async () => { try { const r = await get<OpeningReport>(`/reconciliation/opening${query}`); if (n === asked.current) setData(r) } catch (e) { if (n === asked.current) setData(null); throw e } })
  }, [run])
  // Đối chiếu là báo cáo: người không có quyền xem báo cáo (thủ quỹ, người chỉ xem chứng từ) không tự gọi để nhận lỗi từ chối (rà soát đợt 23).
  const allowed = usePermission('report.view')
  useEffect(() => { if (allowed) load('') }, [load, allowed])
  if (!allowed) return <section className="panel" data-section="opening-reconcile" aria-label="Đối chiếu số dư ban đầu"><h3>Đối chiếu số dư ban đầu</h3>
    <p className="muted" role="status">{missingText(ACTION_NEEDS.reconcile, hasPermission)} Người có quyền xem báo cáo đối chiếu sau khi số dư được ghi sổ.</p></section>
  const day = data?.cutoff ?? cutoff
  const range = { from: day, to: day }
  // Đổi ô ngày mà chưa bấm Đối chiếu: kết quả đang hiện là của ngày cũ, không cho xuất Excel với tiêu đề ngày cũ (rà soát đợt 23).
  const stale = !!data && !!cutoff && cutoff !== (data.cutoff ?? '')
  // Xuất đủ dòng: mục dùng lại của trung tâm bị rút gọn thì tải đủ tại đúng ngày cắt; còn thiếu thì ghi rõ và bỏ chỗ ký (ERP 26).
  const complete = async () => {
    if (!data?.cutoff) throw new Error('Chưa xác định ngày cắt.')
    const all = await openingFull(data.items, data.cutoff, (code, day) => get<ReconcileItem>(`/reconciliation/item?code=${code}&asOf=${day}`))
    const latest = await get<OpeningReport>(`/reconciliation/opening?cutoff=${data.cutoff}`)
    if (JSON.stringify(data) !== JSON.stringify(latest)) throw new Error('Dữ liệu hoặc đợt chuyển số đã thay đổi. Hãy đối chiếu lại.')
    const missing = gaps(all)
    if (data.state === 'InsufficientData') missing.push('Chưa đủ căn cứ xác nhận số đầu kỳ.')
    return { rows: detailRows(all, 'all'), warnings: missing, unsigned: missing.length > 0 }
  }
  return <section className="panel" data-section="opening-reconcile" aria-label="Đối chiếu số dư ban đầu">
    <div className="toolbar"><h3>Đối chiếu số dư ban đầu</h3>
      <label>Ngày cắt dữ liệu <input type="date" value={cutoff || data?.cutoff || ''} onChange={e => setCutoff(e.target.value)} /></label>
      <button disabled={busy} onClick={() => load(cutoff)}>Đối chiếu</button>
      {data && !stale && <ExportButton disabled={busy} fileName="doi-chieu-so-du-ban-dau" sheet="Đối chiếu" title={`Đối chiếu số dư ban đầu ngày ${formatDate(data.cutoff)}`} subtitle={`${data.currency} · ${STATE_VI[data.state] ?? data.state} · ${data.batch ? data.batch.code + ' v' + data.batch.version : 'Chưa có đợt chuyển số'}`} columns={DETAIL_COLUMNS} rows={detailRows(data.items, 'all')} load={complete} />}
    </div>
    <ErrorBox error={error} />
    {stale && <div className="msg error" role="status">{data.cutoff ? `Kết quả bên dưới là của ngày cắt ${formatDate(data.cutoff)}, khác ngày ${formatDate(cutoff)} vừa chọn.` : `Chưa có kết quả cho ngày ${formatDate(cutoff)} vừa chọn.`} Bấm Đối chiếu để xem ngày mới; trong lúc này không xuất Excel.</div>}
    <p className="muted">So sổ cái tại ngày cắt với sổ chi tiết của từng phân hệ, cùng công ty, đơn vị tiền {data?.currency ?? ''}. Chỉ đọc: không sửa, không lập chứng từ.</p>
    {data && <>
      <p><b style={{ color: STATE_COLOR[data.state] }}>{STATE_VI[data.state] ?? data.state}</b>
        {data.batch ? ` · đợt ${data.batch.code} phiên bản ${data.batch.version}${data.batch.status === 'Checked' ? ', đã kiểm' : ', đang khai'}` : data.cutoff ? ' · chưa khai đợt chuyển số cho ngày cắt này' : ''}.
        {data.state === 'InsufficientData' && ' Chưa kết luận được số đầu kỳ đủ và không nhập lặp: xem các mục cảnh báo bên dưới.'}</p>
      <p>{data.cutoff ? `Ngày cắt ${formatDate(data.cutoff)}` : 'Chưa có ngày cắt'}: {data.matched} mục khớp, {data.warnings} mục cảnh báo, {data.differences} mục chênh lệch.
        {data.openingVouchers.length > 0 && <> Chứng từ số dư đầu kỳ: {data.openingVouchers.map(v => `${v.number} (${formatDate(v.postingDate)}, ${VOUCHER_STATUS[v.status] ?? v.status}, Nợ ${formatMoney(v.debit)})`).join('; ')}.</>}</p>
      <div className="scroll"><table className="grid" aria-label="Kết quả đối chiếu số dư ban đầu">
        <thead><tr><th>Mục đối chiếu</th><th>Kết quả</th><th className="num">Số dòng</th><th className="num">Tiền chênh lệch</th><th /></tr></thead>
        <tbody>{data.items.map(i => <tr key={i.code}><td style={{ whiteSpace: 'normal' }}>{i.title}{i.detail && <span className="muted"> — {i.detail}</span>}</td>
          <td style={{ color: STATUS_COLOR[i.status], fontWeight: 600 }}>{STATUS_VI[i.status]}</td><td className="num">{i.count}</td><td className="num">{i.amount === '0' ? '' : formatMoney(i.amount)}</td>
          <td>{i.lines.length > 0 && <button onClick={() => setOpen(open === i.code ? null : i.code)}>{open === i.code ? 'Ẩn' : 'Xem dòng'}</button>}</td></tr>)}</tbody></table></div>
      {data.items.filter(i => i.code === open).map(i => <div key={i.code} className="scroll"><table className="grid" aria-label={`Chi tiết ${i.title}`}>
        <thead><tr><th>Mức</th><th>Phép đối chiếu</th><th>Chứng từ, đối tượng</th><th /><th>Ngày</th><th className="num">Vế thứ nhất</th><th className="num">Vế thứ hai</th><th className="num">Chênh lệch</th><th>Nguyên nhân, cách sửa</th></tr></thead>
        <tbody>{i.lines.map((l, n) => { const to = goTo(l.target, range), unit = l.unit ? ` ${l.unit}` : '', cell = (x: string | null) => (x == null ? '' : formatMoney(x) + unit)
          return <tr key={n}><td style={{ color: STATUS_COLOR[l.status], fontWeight: 600 }}>{STATUS_VI[l.status]}</td><td style={{ whiteSpace: 'normal' }}>{l.check}</td><td style={{ whiteSpace: 'normal' }}>{l.reference}</td>
            <td><button onClick={() => navStore.go?.(to.screen, to.kind, to.intent)}>Đi tới sửa</button></td><td>{formatDate(l.date)}</td>
            <td className="num">{cell(l.left)}</td><td className="num">{cell(l.right)}</td><td className="num"><b>{cell(l.difference)}</b></td><td style={{ whiteSpace: 'normal', minWidth: 200 }}>{l.note}</td></tr> })}</tbody>
      </table>{i.lines.length < i.count && <p className="muted">Đang hiện {i.lines.length} trên {i.count} dòng; Xuất Excel và In tải đủ dòng tại ngày cắt. Xem đủ trên màn ở màn Đối chiếu dữ liệu, chọn tại một ngày là ngày cắt.</p>}</div>)}
    </>}
  </section>
}
