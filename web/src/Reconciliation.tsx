import { Fragment, useCallback, useEffect, useState } from 'react'
import { get } from './api'
import { ErrorBox, ExportButton } from './common'
import { useAction } from './hooks'
import { formatDate, formatMoney, monthStart, optionalDays, today } from './money'
import { navStore } from './nav'
import { useFresh, useResetOnChange } from './fresh'
import { useRemembered } from './remember'
import { DETAIL_COLUMNS, FILTERS, GROUP_VI, ONE_DAY, STATUS_COLOR, STATUS_VI, SUMMARY_COLUMNS, detailRows, differs, gaps, goTo, isCut, scopeQuery, summaryRows, visible, visibleLines, withFull, type Filter, type Loaded, type ReconcileItem, type ReconcileReport } from './reconcile'

interface Period { id: string; periodNo: number; startDate: string; endDate: string }
const DEFAULT_DAYS = '30'
interface View { periodId: string; from: string; to: string; days: string; filter: Filter; open: string[]; ran: boolean }

/** Đối chiếu dữ liệu liên phân hệ. Chỉ đọc: chỉ ra chỗ lệch và mở đúng nơi xử lý, không tự sửa hay lập chứng từ. */
export function ReconciliationView() {
  const [asked] = useState(() => navStore.intent?.periodId)   // từ bảng kiểm đóng kỳ, Tổng quan: đúng kỳ đang xem và chạy luôn
  const initial = (): View => ({ periodId: '', from: monthStart(), to: today(), days: DEFAULT_DAYS, filter: 'all', open: [], ran: false })
  const [v, setV] = useRemembered<View>('reconciliation', initial, asked ? { ...initial(), periodId: asked, ran: true } : undefined)
  const change = (next: Partial<View>) => setV(x => ({ ...x, ...next }))
  const [periods, setPeriods] = useState<Period[] | null>(null)
  const scope = scopeQuery(v)
  const key = `${scope}|${v.days}`
  const { value: data, ready, load: fetchData } = useFresh<ReconcileReport>(key)
  const [full, setFull] = useState<Record<string, Loaded>>({})
  const [stale, setStale] = useState('')
  useResetOnChange(key, () => { setFull({}); setStale('') })
  const { busy, error, run } = useAction()

  useEffect(() => { void run(async () => {
    const list = await get<Period[]>('/periods')
    setPeriods(list)
    // Lần đầu mở: kỳ đang chứa hôm nay, chưa có thì kỳ cuối cùng.
    setV(x => (x.periodId || x.ran ? x : { ...x, periodId: (list.find(p => p.startDate <= today() && today() <= p.endDate) ?? list.at(-1))?.id ?? '' }))
  }) }, [run, setV])
  const query = useCallback(() => {
    const days = optionalDays(v.days, 'Số ngày quá hạn hóa đơn')
    return `${scope}${days == null ? '' : `&overdueDays=${days}`}`
  }, [scope, v.days])
  const load = useCallback(() => run(async () => { const q = query(); setFull({}); setStale(''); await fetchData(() => get<ReconcileReport>(`/reconciliation?${q}`)) }), [run, fetchData, query])
  // Quay lại từ màn xử lý, hoặc được màn khác mở kèm kỳ: tự chạy lại một lần để thấy số mới. Đổi điều kiện thì chờ bấm nút.
  const [auto] = useState(v.ran)
  useEffect(() => { if (auto) void load() }, [])   // eslint-disable-line react-hooks/exhaustive-deps
  const fetchItem = async (code: string) => { const q = query(); return get<ReconcileItem>(`/reconciliation/item?code=${code}&${q}`) }
  // Phản hồi mang theo phạm vi lúc hỏi: đổi kỳ trong lúc chờ thì bản cũ không thay vào kỳ mới. Dữ liệu đổi sau lần chạy thì báo chạy lại, không ghép.
  const loadItem = (code: string) => run(async () => {
    const asked = key, item = await fetchItem(code)
    if (differs(item, data?.dataVersion)) { setStale(`Dữ liệu đã thay đổi sau lần chạy đối chiếu (mục ${item.title}). Bấm Chạy đối chiếu toàn bộ để xem số mới; không ghép số của hai thời điểm.`); return }
    setFull(f => ({ ...f, [code]: { scope: asked, item } }))
  })

  const items = data ? withFull(data.items, full, key, data.dataVersion) : []
  const shown = items.filter(i => visible(i, v.filter))
  const count = (s: ReconcileItem['status']) => items.filter(i => i.status === s).length   // huy hiệu đếm từ đúng các mục đang hiện (kể cả mục đã tải đủ)
  const range = data && { from: data.from, to: data.to }
  const toggle = (code: string) => change({ open: v.open.includes(code) ? v.open.filter(c => c !== code) : [...v.open, code] })
  const subtitle = data ? `${data.periodNo ? `Kỳ ${data.periodNo}: ` : ''}từ ${formatDate(data.from)} đến ${formatDate(data.to)}` : ''
  // Biên bản luôn có đủ dòng: mục nào đang hiện rút gọn thì tải đủ trước khi tạo tệp.
  const complete = async () => {
    const extra: Record<string, Loaded> = {}
    for (const i of shown.filter(x => isCut(x) && x.lines.length < x.count)) {
      const item = await fetchItem(i.code)
      if (differs(item, data?.dataVersion)) throw new Error(`Dữ liệu đã thay đổi sau lần chạy đối chiếu (mục ${item.title}): chạy lại đối chiếu rồi mới xuất biên bản.`)
      extra[i.code] = { scope: key, item }
    }
    const all = withFull(shown, extra, key, data?.dataVersion)
    const missing = gaps(all)
    return { rows: summaryRows(all, v.filter), sections: [{ name: 'Chi tiết', columns: DETAIL_COLUMNS, rows: detailRows(all, v.filter) }], warnings: missing, unsigned: missing.length > 0 }
  }

  return (
    <>
      <div className="toolbar"><h2>Đối chiếu dữ liệu</h2>
        <label>Kỳ kế toán<select value={v.periodId} onChange={e => change({ periodId: e.target.value })}>
          <option value="">Khoảng ngày khác</option><option value={ONE_DAY}>Tại một ngày</option>
          {v.periodId && v.periodId !== ONE_DAY && !periods?.some(p => p.id === v.periodId) && <option value={v.periodId}>Đang tải kỳ…</option>}
          {periods?.map(p => <option key={p.id} value={p.id}>Kỳ {p.periodNo} ({formatDate(p.startDate)} – {formatDate(p.endDate)})</option>)}</select></label>
        {v.periodId === ONE_DAY && <label title="Số dư tính đến hết ngày này, chứng từ phát sinh tính từ đầu kỳ chứa ngày này">Tại ngày<input type="date" value={v.to} onChange={e => change({ to: e.target.value })} /></label>}
        {!v.periodId && <><label>Từ ngày<input type="date" value={v.from} onChange={e => change({ from: e.target.value })} /></label>
          <label>Đến ngày<input type="date" value={v.to} onChange={e => change({ to: e.target.value })} /></label></>}
        <label title="Hàng đã nhận hoặc đã giao quá số ngày này mà chưa có hóa đơn thì chuyển từ chờ xử lý thành cảnh báo">Quá hạn hóa đơn (ngày)<input inputMode="numeric" style={{ width: 60 }} value={v.days} onChange={e => change({ days: e.target.value })} /></label>
        <button className="primary" disabled={busy || (!v.periodId && !v.from) || ((!v.periodId || v.periodId === ONE_DAY) && !v.to)} onClick={() => { change({ ran: true }); void load() }}>Chạy đối chiếu toàn bộ</button>
        {data && <ExportButton disabled={!ready} fileName={`Bien_ban_doi_chieu_${data.from}_${data.to}`} sheet="Tổng hợp" title="Biên bản đối chiếu dữ liệu" subtitle={subtitle} columns={SUMMARY_COLUMNS} rows={summaryRows(shown, v.filter)} load={complete}
          warnings={v.filter === 'all' ? undefined : [`Biên bản chỉ gồm: ${FILTERS.find(f => f.key === v.filter)!.label}.`]} />}
      </div>
      <ErrorBox error={error} />
      {stale && <p className="msg warn" role="alert">{stale}</p>}
      {!data && !busy && !error && <p className="muted">Chọn kỳ kế toán, một ngày hoặc khoảng ngày rồi bấm Chạy đối chiếu toàn bộ. Phần mềm chỉ so số liệu và chỉ ra chỗ lệch, không sửa sổ và không lập chứng từ.</p>}
      {busy && !data && v.ran && <p className="muted" role="status">Đang đối chiếu…</p>}
      {data && range && <>
        <div className="toolbar" role="status" aria-label="Tóm tắt đối chiếu">
          <span>{subtitle}:</span>
          {([['Matched', count('Matched'), 'mục khớp'], ['Difference', count('Difference'), 'mục chênh lệch'], ['Warning', count('Warning'), 'mục cảnh báo'], ['CarryOver', count('CarryOver'), 'mục chờ xử lý, chuyển kỳ']] as const).map(([s, n, text]) =>
            <span key={s} className="badge" style={{ fontSize: 14, padding: '3px 12px', ...(n > 0 ? { color: STATUS_COLOR[s], borderColor: STATUS_COLOR[s] } : {}) }}><b>{n}</b> {text}</span>)}
        </div>
        <div className="toolbar" role="group" aria-label="Lọc theo kết quả">
          {FILTERS.map(f => <button key={f.key} className={v.filter === f.key ? 'primary' : ''} aria-pressed={v.filter === f.key} onClick={() => change({ filter: f.key })}>{f.label} ({items.filter(i => visible(i, f.key)).length})</button>)}
        </div>
        <div className="scroll"><table className="grid">
          <thead><tr><th>Kết quả</th><th>Mục đối chiếu</th><th className="num" title="Mỗi chứng từ, đối tượng có chênh lệch đếm một lần">Chứng từ lệch</th><th className="num">Tổng số dòng</th><th className="num" title="Mỗi sự cố cộng một lần theo trị tuyệt đối: đổi tài khoản 25 triệu là 25 triệu, không phải 50">Tiền chênh lệch</th><th className="num" title="Vế thứ nhất trừ vế thứ hai, có dấu; sai lệch ngược chiều giữa các sự cố có thể bù nhau ở đây nhưng không bù ở cột Tiền chênh lệch">Chênh ròng</th><th className="num">Chờ xử lý, cảnh báo</th><th>Số liệu đã so</th></tr></thead>
          <tbody>
            {shown.map((i, n) => {
              const open = v.open.includes(i.code) && i.count > 0
              return <Fragment key={i.code}>
                {i.group !== shown[n - 1]?.group && <tr><th colSpan={8} style={{ textAlign: 'left' }}>{GROUP_VI[i.group]}</th></tr>}
                <tr style={{ cursor: i.count > 0 ? 'pointer' : undefined }} onClick={() => i.count > 0 && toggle(i.code)}>
                  <td style={{ color: STATUS_COLOR[i.status], fontWeight: 600 }}>{STATUS_VI[i.status]}</td>
                  <td style={{ whiteSpace: 'normal', minWidth: 200 }}>{i.count > 0 ? <button className="link" aria-expanded={open} onClick={e => { e.stopPropagation(); toggle(i.code) }}>{open ? '▾' : '▸'} {i.title}</button> : i.title}</td>
                  <td className="num">{i.wrongCount > 0 ? <b>{i.wrongCount}</b> : 0}</td><td className="num">{i.count}</td><td className="num">{formatMoney(i.amount)}</td><td className="num">{formatMoney(i.netAmount ?? '0')}</td><td className="num">{formatMoney(i.pendingAmount)}</td>
                  <td className="muted" style={{ whiteSpace: 'normal', minWidth: 200 }}>{i.detail}</td>
                </tr>
                {open && <tr><td colSpan={8} style={{ whiteSpace: 'normal' }}><Lines item={i} filter={v.filter} range={range} busy={busy} onMore={() => loadItem(i.code)} /></td></tr>}
              </Fragment>
            })}
            {shown.length === 0 && <tr><td colSpan={8} className="muted">Không có mục nào thuộc nhóm này.</td></tr>}
          </tbody>
        </table></div>
      </>}
    </>
  )
}

function Lines({ item, filter, range, busy, onMore }: { item: ReconcileItem; filter: Filter; range: { from: string; to: string }; busy: boolean; onMore: () => void }) {
  const lines = visibleLines(item.lines, filter)
  return (
    <>
      <div className="scroll"><table className="grid" aria-label={`Chi tiết ${item.title}`}>
        <thead><tr><th>Mức</th><th>Phép đối chiếu</th><th>Chứng từ, đối tượng</th><th /><th>Ngày</th><th className="num">Vế thứ nhất</th><th className="num">Vế thứ hai</th><th className="num">Chênh lệch</th><th>Nguyên nhân</th></tr></thead>
        <tbody>{lines.map((l, n) => {
          const to = goTo(l.target, range), unit = l.unit ? ` ${l.unit}` : ''
          const cell = (x: string | null) => (x == null ? '' : formatMoney(x) + unit)
          return <tr key={n}>
            <td style={{ color: STATUS_COLOR[l.status], fontWeight: 600 }}>{STATUS_VI[l.status]}</td><td style={{ whiteSpace: 'normal', minWidth: 120 }}>{l.check}</td><td style={{ whiteSpace: 'normal', minWidth: 120 }}>{l.reference}</td><td><button onClick={() => navStore.go?.(to.screen, to.kind, to.intent)}>Đi tới xử lý</button></td><td>{formatDate(l.date)}</td>
            <td className="num">{cell(l.left)}</td><td className="num">{cell(l.right)}</td><td className="num"><b>{cell(l.difference)}</b></td>
            <td style={{ whiteSpace: 'normal', minWidth: 200 }}>{l.note}</td></tr>
        })}</tbody>
      </table></div>
      {isCut(item) && item.lines.length < item.count && <p className="muted">Đang hiện {item.lines.length} trên {item.count} dòng, dòng nặng hơn xếp trước. <button disabled={busy} onClick={onMore}>Tải đủ {item.count} dòng</button></p>}
      {item.truncated && item.lines.length >= item.count && <p className="msg warn">Máy chủ chưa liệt kê hết dòng của mục này vì chạm giới hạn an toàn: chọn khoảng ngày ngắn hơn. Biên bản xuất lúc này ghi rõ là chưa đủ dòng, không dùng để ký.</p>}
    </>
  )
}
