import { useCallback, useEffect, useState } from 'react'
import { get, post, put, type Account } from './api'
import { askConfirm } from './ask'
import { AccountSelect, ErrorBox } from './common'
import { useAction } from './hooks'
import { MoneyInput } from './MoneyInput'
import { addMoney, formatDate, formatMoney, today } from './money'
import { BATCH_STATUS_VI, MODULES, batchBody, emptyForm, formOf, formProblem, parseTotals, type OpeningBatch, type OpeningBatchForm } from './openingbatch'
import { usePermission } from './perms'

interface WarehouseLite { id: string; code: string; name: string; isActive: boolean }

/**
 * Đợt chuyển số đầu kỳ (rà soát đợt 23): khai ngày cắt, nguồn, phân hệ, kho, TK trung gian và tổng kiểm soát lấy từ hệ thống cũ; người kiểm xác nhận khi đối chiếu
 * số dư ban đầu không còn chênh lệch. Công ty mới xác nhận không có số đầu kỳ kèm lý do. Không tạo chứng từ: nhập số dư, tồn kho ở các thẻ bên dưới và chọn đợt.
 */
export function OpeningBatchPanel({ onChanged }: { onChanged?: () => void }) {
  const canDeclare = usePermission('voucher.create'), canApprove = usePermission('voucher.approve'), canReport = usePermission('report.view')
  const [list, setList] = useState<OpeningBatch[] | null>(null)
  const [editing, setEditing] = useState<{ id: string | null; rowVersion: number; form: OpeningBatchForm } | null>(null)
  const [accounts, setAccounts] = useState<Account[]>([])
  const [warehouses, setWarehouses] = useState<WarehouseLite[]>([])
  const [paste, setPaste] = useState('')
  const [info, setInfo] = useState('')
  const { busy, error, run } = useAction()
  const load = useCallback(() => run(async () => setList(await get<OpeningBatch[]>('/opening-batches'))), [run])
  useEffect(() => { load() }, [load])
  const open = (b: OpeningBatch | null) => run(async () => {
    setInfo(''); setPaste('')
    if (accounts.length === 0) setAccounts(await get<Account[]>('/accounts'))
    if (warehouses.length === 0) setWarehouses(await get<WarehouseLite[]>('/warehouses'))
    setEditing(b ? { id: b.id, rowVersion: b.rowVersion, form: formOf(b) } : { id: null, rowVersion: 0, form: emptyForm(`${today().slice(0, 4)}-01-01`) })
  })
  const set = (patch: Partial<OpeningBatchForm>) => setEditing(e => (e ? { ...e, form: { ...e.form, ...patch } } : e))
  const problem = editing ? formProblem(editing.form) : null
  const save = () => editing && run(async () => {
    const body = batchBody(editing.form)
    const saved = editing.id ? await put<OpeningBatch>(`/opening-batches/${editing.id}`, { rowVersion: editing.rowVersion, batch: body }) : await post<OpeningBatch>('/opening-batches', body)
    setEditing(null); setInfo(`Đã lưu đợt ${saved.code}, phiên bản ${saved.version}.`); await load(); onChanged?.()
  })
  const act = (b: OpeningBatch, action: 'check' | 'reopen' | 'cancel') => run(async () => {
    if (action === 'cancel' && !await askConfirm(`Bỏ đợt ${b.code}?`, 'Đợt chưa có lần nhập nào còn hiệu lực mới bỏ được.', 'Bỏ đợt')) return
    await post(`/opening-batches/${b.id}/${action}`, { rowVersion: b.rowVersion })
    setInfo(action === 'check' ? `Đã kiểm đợt ${b.code}.` : action === 'reopen' ? `Đã mở lại đợt ${b.code}; nhập bổ sung xong phải kiểm lại.` : `Đã bỏ đợt ${b.code}.`)
    await load(); onChanged?.()
  })
  const f = editing?.form
  return <section className="panel" data-section="opening-batches" aria-label="Đợt chuyển số đầu kỳ">
    <div className="toolbar"><h3>Đợt chuyển số đầu kỳ</h3>
      <button disabled={busy || !canDeclare} title={canDeclare ? undefined : 'Cần quyền lập chứng từ (voucher.create) để khai đợt.'} onClick={() => open(null)}>Khai đợt mới</button></div>
    <p className="muted">Khai ngày cắt, nguồn, phân hệ, kho, TK trung gian và tổng dư Nợ, dư Có theo tài khoản lấy từ hệ thống cũ. Tổng này là căn cứ độc lập để phát hiện nhập lặp hoặc thiếu nguồn;
      số dư đầu kỳ chỉ coi là xong khi người kiểm xác nhận đợt. Công ty mới chưa có số dư thì khai đợt và đánh dấu không có số đầu kỳ.</p>
    <ErrorBox error={error} />
    {info && !error && <div className="msg ok" role="status">{info}</div>}
    {list && list.length === 0 && !editing && <p className="muted">Chưa khai đợt chuyển số nào.</p>}
    {list && list.length > 0 && <div className="scroll"><table className="grid" aria-label="Danh sách đợt chuyển số">
      <thead><tr><th>Mã đợt</th><th>Ngày cắt</th><th>Phiên bản</th><th>Nguồn</th><th>Phân hệ, kho</th><th className="num">Tổng kiểm soát Nợ</th><th>Lần nhập</th><th>Trạng thái</th><th /></tr></thead>
      <tbody>{list.map(b => <tr key={b.id}>
        <td>{b.code}</td><td>{formatDate(b.cutoff)}</td><td>{b.version}</td><td style={{ whiteSpace: 'normal' }}>{b.sourceSystem}</td>
        <td style={{ whiteSpace: 'normal' }}>{b.noOpening ? `Không có số đầu kỳ: ${b.noOpeningReason}` : `${b.modules.map(m => MODULES.find(x => x.code === m)?.label ?? m).join(', ')}${b.warehouses.length ? ` · kho ${b.warehouses.join(', ')}` : ''}${b.clearingAccountCode ? ` · TK trung gian ${b.clearingAccountCode}` : ''}`}</td>
        <td className="num">{b.noOpening ? '' : formatMoney(addMoney(b.totals.map(t => t.debit)))}</td>
        <td style={{ whiteSpace: 'normal' }}>{b.entries.filter(e => !e.released).map(e => `${e.kind === 'OPB' ? e.voucherNumber : e.documents}${e.reason ? ` (bổ sung: ${e.reason})` : ''}`).join('; ')}</td>
        <td>{BATCH_STATUS_VI[b.status] ?? b.status}{b.checkedBy ? ` · ${b.checkedBy}` : ''}</td>
        <td><div className="toolbar">
          {b.status === 'Draft' && <button disabled={busy || !canDeclare} onClick={() => open(b)}>Sửa</button>}
          {b.status === 'Draft' && <button disabled={busy || !canApprove || !canReport} title={canApprove && canReport ? 'Chỉ kiểm được khi đối chiếu số dư ban đầu không còn chênh lệch và đủ dữ liệu' : 'Cần quyền duyệt chứng từ và xem báo cáo để kiểm đợt.'} onClick={() => act(b, 'check')}>Kiểm</button>}
          {b.status === 'Checked' && <button disabled={busy || !canDeclare} onClick={() => act(b, 'reopen')}>Mở lại</button>}
          {b.status === 'Draft' && <button disabled={busy || !canDeclare} onClick={() => act(b, 'cancel')}>Bỏ</button>}
        </div></td></tr>)}</tbody></table></div>}
    {editing && f && <div className="panel" aria-label="Khai đợt chuyển số">
      <div className="form-row">
        <label>Mã đợt <input value={f.code} disabled={!!editing.id} onChange={e => set({ code: e.target.value })} /></label>
        <label>Ngày cắt <input type="date" value={f.cutoff} onChange={e => set({ cutoff: e.target.value })} /></label>
        <label style={{ flex: 1 }}>Hệ thống nguồn <input value={f.sourceSystem} onChange={e => set({ sourceSystem: e.target.value })} placeholder="Phần mềm cũ, tệp, người cung cấp số" /></label>
      </div>
      <label><input type="checkbox" checked={f.noOpening} onChange={e => set({ noOpening: e.target.checked })} /> Công ty không có số đầu kỳ tại ngày cắt</label>
      {f.noOpening ? <label style={{ display: 'flex' }}>Lý do <input style={{ flex: 1 }} value={f.noOpeningReason} onChange={e => set({ noOpeningReason: e.target.value })} placeholder="Ví dụ: công ty mới thành lập, chưa phát sinh" /></label> : <>
        <fieldset><legend>Phân hệ chuyển số</legend>{MODULES.map(m => <label key={m.code}><input type="checkbox" checked={f.modules.includes(m.code)}
          onChange={e => set({ modules: e.target.checked ? [...f.modules, m.code] : f.modules.filter(x => x !== m.code) })} /> {m.label}{m.detail ? '' : ' (chưa có sổ chi tiết, chỉ so với sổ cái)'}</label>)}</fieldset>
        {f.modules.includes('STOCK') && <div className="form-row">
          <label>TK trung gian tồn kho đầu kỳ <AccountSelect accounts={accounts} filter={a => !a.requiresPartner} value={accounts.find(a => a.code === f.clearingAccountCode)?.id ?? ''}
            onChange={id => set({ clearingAccountCode: accounts.find(a => a.id === id)?.code ?? '' })} ariaLabel="TK trung gian" /></label>
          <fieldset><legend>Kho có tồn đầu kỳ</legend>{warehouses.filter(w => w.isActive || f.warehouseCodes.includes(w.code)).map(w => <label key={w.id}><input type="checkbox" checked={f.warehouseCodes.includes(w.code)}
            onChange={e => set({ warehouseCodes: e.target.checked ? [...f.warehouseCodes, w.code] : f.warehouseCodes.filter(x => x !== w.code) })} /> {w.code} – {w.name}</label>)}</fieldset>
        </div>}
        <div className="form-row"><label>Số dòng số dư của nguồn cũ <input inputMode="numeric" value={f.expectedLines} onChange={e => set({ expectedLines: e.target.value })} placeholder="để trống nếu không có" /></label></div>
        <h4>Tổng kiểm soát theo tài khoản (từ hệ thống cũ)</h4>
        <div className="scroll"><table className="grid" aria-label="Tổng kiểm soát">
          <thead><tr><th>Tài khoản</th><th className="num">Dư Nợ</th><th className="num">Dư Có</th><th /></tr></thead>
          <tbody>{f.totals.map((t, i) => <tr key={i}>
            <td><AccountSelect accounts={accounts} value={accounts.find(a => a.code === t.accountCode)?.id ?? ''} ariaLabel={`Tài khoản dòng ${i + 1}`}
              onChange={id => set({ totals: f.totals.map((x, j) => (j === i ? { ...x, accountCode: accounts.find(a => a.id === id)?.code ?? '' } : x)) })} /></td>
            <td><MoneyInput aria-label={`Dư Nợ dòng ${i + 1}`} value={t.debit} onChange={e => set({ totals: f.totals.map((x, j) => (j === i ? { ...x, debit: e.target.value } : x)) })} /></td>
            <td><MoneyInput aria-label={`Dư Có dòng ${i + 1}`} value={t.credit} onChange={e => set({ totals: f.totals.map((x, j) => (j === i ? { ...x, credit: e.target.value } : x)) })} /></td>
            <td><button onClick={() => set({ totals: f.totals.filter((_, j) => j !== i) })}>Xóa</button></td></tr>)}</tbody></table></div>
        <div className="toolbar"><button onClick={() => set({ totals: [...f.totals, { accountCode: '', debit: '', credit: '' }] })}>Thêm dòng</button></div>
        <label style={{ display: 'flex', flexDirection: 'column' }}>Dán từ Excel (mỗi dòng: mã TK, dư Nợ, dư Có)
          <textarea rows={3} value={paste} onChange={e => setPaste(e.target.value)} /></label>
        {paste.trim() && (() => { const r = parseTotals(paste); return <div className="toolbar">
          <button onClick={() => { set({ totals: [...f.totals.filter(t => t.accountCode), ...r.rows] }); setPaste('') }} disabled={r.rows.length === 0}>Thêm {r.rows.length} dòng đã dán</button>
          {r.errors.length > 0 && <span className="msg error">{r.errors.join(' ')}</span>}</div> })()}
      </>}
      <label style={{ display: 'flex' }}>Ghi chú <input style={{ flex: 1 }} value={f.note} onChange={e => set({ note: e.target.value })} /></label>
      {problem && <p className="muted">{problem}</p>}
      <div className="toolbar"><button className="primary" disabled={busy || !!problem} onClick={save}>{editing.id ? 'Lưu (tăng phiên bản)' : 'Lưu đợt'}</button><button onClick={() => setEditing(null)}>Bỏ</button></div>
    </div>}
  </section>
}
