import { useEffect, useState } from 'react'
import { get, put } from './api'
import { ErrorBox, Modal } from './common'
import { useAction } from './hooks'
import { PrintJob } from './print'
import type { PrintLayout } from './printlayout'
import { loadSample } from './printdata'
import { Sample } from './PrintSample'
import { choiceOf, FONT_SIZES, mergeChoice, type PrintChoice } from './printchoice'

interface Row { kind: string; name: string; company: PrintLayout; companyName: string; mine: PrintChoice }
const PAGES = { auto: 'Tự chọn', portrait: 'Dọc', landscape: 'Ngang' }, COLORS = { mono: 'Đen trắng', brand: 'Tiêu đề xanh đậm' }

/** Nút mở tùy chọn in của riêng người đang đăng nhập tại công ty đang mở. */
export function PrintPrefsButton() {
  const [open, setOpen] = useState(false)
  return <><button type="button" onClick={() => setOpen(true)}>Tùy chọn in</button>{open && <PrintPrefs onClose={() => setOpen(false)} />}</>
}

function PrintPrefs({ onClose }: { onClose: () => void }) {
  const [rows, setRows] = useState<Row[]>([])
  const [kind, setKind] = useState('')
  const [choice, setChoice] = useState<PrintChoice>(choiceOf({}))
  const [preview, setPreview] = useState<PrintLayout | null>(null)
  const [info, setInfo] = useState('')
  const { busy, error, run } = useAction()
  const show = (list: Row[], k: string) => { setKind(k); setChoice(choiceOf(list.find(r => r.kind === k)?.mine ?? {})) }
  useEffect(() => { run(async () => { const list = await get<Row[]>('/print-preferences'); setRows(list); show(list, list[0]?.kind ?? '') }) }, [run])
  const row = rows.find(r => r.kind === kind)
  const save = (mine: PrintChoice, text: string) => run(async () => {
    await put(`/print-preferences/${kind}`, mine)
    const list = await get<Row[]>('/print-preferences'); setRows(list); show(list, kind); setInfo(text)
  })
  const set = (p: Partial<PrintChoice>) => { setInfo(''); setChoice(c => ({ ...c, ...p })) }
  const company = row?.company, saved = JSON.stringify(choiceOf(row?.mine ?? {})), dirty = JSON.stringify(choice) !== saved
  return <Modal title="Tùy chọn in của tôi" busy={busy} onClose={onClose} footer={<>
    <button disabled={busy || !company} onClick={() => setPreview(mergeChoice(company!, choice))}>In thử</button>
    <button disabled={busy || saved === JSON.stringify(choiceOf({}))} onClick={() => save(choiceOf({}), 'Đã về mẫu công ty.')}>Về mẫu công ty</button>
    <button className="primary" disabled={busy || !dirty} onClick={() => save(choice, 'Đã lưu tùy chọn in của riêng bạn.')}>Lưu</button></>}>
    <ErrorBox error={error} />
    {info && !error && <div className="msg ok" role="status">{info}</div>}
    <label>Bản in <select value={kind} disabled={busy} onChange={e => { setInfo(''); show(rows, e.target.value) }}>{rows.map(r => <option key={r.kind} value={r.kind}>{r.name}</option>)}</select></label>
    {company && <div className="form-row">
      <label>Khổ giấy <select value={choice.paper ?? ''} onChange={e => set({ paper: (e.target.value || null) as PrintChoice['paper'] })}><option value="">Theo công ty ({company.paper})</option><option>A4</option><option>A5</option><option>A3</option></select></label>
      <label>Chiều giấy <select value={choice.orientation ?? ''} onChange={e => set({ orientation: (e.target.value || null) as PrintChoice['orientation'] })}><option value="">Theo công ty ({PAGES[company.orientation].toLowerCase()})</option>{Object.entries(PAGES).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select></label>
      <label>Cỡ chữ <select value={choice.fontSize ?? ''} onChange={e => set({ fontSize: e.target.value || null })}><option value="">Theo công ty ({company.fontSize.replace('.', ',')} pt)</option>{FONT_SIZES.map(s => <option key={s} value={s}>{s.replace('.', ',')} pt</option>)}</select></label>
      <label>Màu <select value={choice.color ?? ''} onChange={e => set({ color: (e.target.value || null) as PrintChoice['color'] })}><option value="">Theo công ty ({COLORS[company.color].toLowerCase()})</option>{Object.entries(COLORS).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select></label>
      <label>Số liên <select value={choice.copies ?? ''} onChange={e => set({ copies: e.target.value ? Number(e.target.value) : null })}><option value="">Theo công ty ({company.copies})</option>{[1, 2, 3, 4, 5].map(n => <option key={n}>{n}</option>)}</select></label>
    </div>}
    <p className="muted">Chỉ áp dụng cho bản in của tài khoản này tại công ty đang mở. Logo, địa chỉ, ô ký và chân trang theo mẫu công ty đã duyệt. Báo cáo tài chính luôn in theo mẫu quy định.</p>
    {preview && <PrintJob onDone={() => setPreview(null)} load={() => loadSample(preview)} label="Bản in thử">{d => <Sample data={d} />}</PrintJob>}
  </Modal>
}
