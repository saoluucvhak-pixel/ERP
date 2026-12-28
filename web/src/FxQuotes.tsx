import { useCallback, useEffect, useState } from 'react'
import { api, get, post } from './api'
import { ErrorBox } from './common'
import { useAction } from './hooks'
import { formatDate, formatMoney, parseRate, today } from './money'
import { QtyInput } from './QtyInput'
import { useCurrencies } from './currencies'
import { usePermission } from './perms'

type FxQuoteKind = 'Buy' | 'Sell' | 'Transfer' | 'Central'
interface FxQuote { id: string; currency: string; date: string; source: string; kind: FxQuoteKind; exchangeRate: string; note: string | null; rowVersion: number }
const KIND_VI: Record<FxQuoteKind, string> = { Buy: 'Mua', Sell: 'Bán', Transfer: 'Chuyển khoản', Central: 'Trung tâm (NHNN)' }

/** Bảng tỷ giá theo ngày, nguồn và loại. Chỉ để gợi ý trên chứng từ: chứng từ đã lập giữ tỷ giá của nó dù sửa, xóa dòng ở đây. */
interface BankSetting { bank: string | null; options: string[] }

/** onChange: sau khi lưu, xóa tỷ giá hoặc đổi ngân hàng mặc định, để màn hình đánh giá lại lấy lại tỷ giá gợi ý. */
export function FxQuotesPanel({ onChange }: { onChange?: () => void } = {}) {
  const currencies = useCurrencies()
  const canEdit = usePermission('catalog.manage')
  const canConfig = usePermission('config.manage')
  const [bank, setBank] = useState<BankSetting>({ bank: null, options: [] })
  const [cur, setCur] = useState('')
  const [rows, setRows] = useState<FxQuote[]>([])
  const [f, setF] = useState({ currency: 'USD', date: today(), source: '', kind: 'Buy' as FxQuoteKind, rate: '', note: '' })
  const [info, setInfo] = useState('')
  const { busy, error, run, setError } = useAction()
  const query = cur ? `?currency=${cur}` : ''
  const load = useCallback(() => run(async () => { setRows(await get<FxQuote[]>(`/fx-quotes${query}`)); setBank(await get<BankSetting>('/fx-quotes/bank')) }), [run, query])
  useEffect(() => { load() }, [load])
  const foreign = currencies.filter(c => c.code !== 'VND')
  const save = () => {
    const rate = parseRate(f.rate)
    if (!rate || rate === '0') { setError(new Error('Tỷ giá không hợp lệ (lớn hơn 0, tối đa 6 số lẻ).')); return }
    run(async () => { await post('/fx-quotes', { currency: f.currency, date: f.date, source: f.source.trim(), kind: f.kind, exchangeRate: rate, note: f.note.trim() || null })
      setInfo(`Đã lưu tỷ giá ${KIND_VI[f.kind].toLowerCase()} ${f.currency} của ${f.source.trim()} ngày ${formatDate(f.date)}.`); setF(x => ({ ...x, rate: '', note: '' })); await load(); onChange?.() })
  }
  return <section className="panel" data-section="rates" aria-label="Bảng tỷ giá">
    <div className="toolbar"><h3>Bảng tỷ giá</h3>
      <label>Loại tiền <select aria-label="Lọc loại tiền" value={cur} onChange={e => setCur(e.target.value)}><option value="">Tất cả</option>{foreign.map(c => <option key={c.code}>{c.code}</option>)}</select></label></div>
    <ErrorBox error={error} />
    {info && !error && <div className="msg ok">{info}</div>}
    <p className="muted">Hóa đơn bán, phải thu gợi ý tỷ giá mua; hóa đơn mua, phải trả gợi ý tỷ giá bán, lấy ngày công bố gần nhất không sau ngày hóa đơn. Người lập vẫn sửa được. Chứng từ đã lập không đổi theo bảng này.</p>
    <div className="form-row">
      <label>Ngân hàng lấy tỷ giá khi đánh giá lại, dự báo <select aria-label="Ngân hàng mặc định" disabled={busy || !canConfig} value={bank.bank ?? ''}
        onChange={e => { const b = e.target.value; run(async () => { await api('PUT', '/fx-quotes/bank', { bank: b || null }); setInfo(b ? `Đánh giá lại, dự báo sẽ lấy tỷ giá của ${b}.` : 'Đã bỏ chọn ngân hàng mặc định.'); await load(); onChange?.() }) }}>
        <option value="">Chưa chọn</option>{bank.options.map(o => <option key={o}>{o}</option>)}</select></label>
      {!canConfig && <span className="muted">Cần quyền thiết lập hệ thống để đổi.</span>}
    </div>
    {canEdit && <div className="form-row">
      <label>Loại tiền <select aria-label="Loại tiền tỷ giá" value={f.currency} onChange={e => setF(x => ({ ...x, currency: e.target.value }))}>{foreign.map(c => <option key={c.code}>{c.code}</option>)}</select></label>
      <label>Ngày <input type="date" aria-label="Ngày tỷ giá" value={f.date} onChange={e => setF(x => ({ ...x, date: e.target.value }))} /></label>
      <label>Nguồn (ngân hàng) <input aria-label="Nguồn tỷ giá" value={f.source} placeholder="vd Vietcombank" onChange={e => setF(x => ({ ...x, source: e.target.value }))} /></label>
      <label>Loại <select aria-label="Loại tỷ giá" value={f.kind} onChange={e => setF(x => ({ ...x, kind: e.target.value as FxQuoteKind }))}>{(Object.keys(KIND_VI) as FxQuoteKind[]).map(k => <option key={k} value={k}>{KIND_VI[k]}</option>)}</select></label>
      <label>Tỷ giá <QtyInput className="num" aria-label="Tỷ giá" value={f.rate} onChange={e => setF(x => ({ ...x, rate: e.target.value }))} size={10} /></label>
      <label>Ghi chú <input aria-label="Ghi chú tỷ giá" value={f.note} onChange={e => setF(x => ({ ...x, note: e.target.value }))} /></label>
      <button disabled={busy || !f.source.trim() || !f.rate.trim()} onClick={save}>Lưu tỷ giá</button>
    </div>}
    <div className="scroll"><table className="grid"><thead><tr><th>Ngày</th><th>Loại tiền</th><th>Nguồn</th><th>Loại</th><th className="num">Tỷ giá</th><th>Ghi chú</th><th /></tr></thead>
      <tbody>{rows.map(r => <tr key={r.id}><td>{formatDate(r.date)}</td><td>{r.currency}</td><td>{r.source}</td><td>{KIND_VI[r.kind]}</td><td className="num">{formatMoney(r.exchangeRate)}</td><td>{r.note}</td>
        <td>{canEdit && <button disabled={busy} onClick={() => run(async () => { await api('DELETE', `/fx-quotes/${r.id}?rowVersion=${r.rowVersion}`); setInfo('Đã xóa một dòng tỷ giá. Chứng từ đã lập không đổi.'); await load(); onChange?.() })}>Xóa</button>}</td></tr>)}
        {!busy && rows.length === 0 && <tr><td colSpan={7} className="muted">Chưa có tỷ giá nào.</td></tr>}</tbody></table></div>
  </section>
}
