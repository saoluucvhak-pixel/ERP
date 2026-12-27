import { useCallback, useEffect, useState } from 'react'
import { get, post, put } from './api'
import { askConfirm, askForm } from './ask'
import { ErrorBox, Modal } from './common'
import { useAction } from './hooks'
import { formatDate, parseMoney, today } from './money'
import { usePermission } from './perms'
import { PrintJob } from './print'
import { loadSample } from './printdata'
import { FormJob } from './FormPrint'
import { templateKind, VOUCHER_FORMS } from './voucherforms'
import { Sample } from './PrintSample'
import { STANDARD, type PrintLayout, type PrintSigner } from './printlayout'

interface Entry { kind: string; name: string; where: string; nature: 'Internal' | 'Voucher' | 'Statutory' | 'Partner'; customizable: boolean; note: string }
interface Row { id: string; kind: string; name: string; version: number; status: 'Draft' | 'Approved' | 'Retired'; layout: PrintLayout; effectiveFrom: string | null; retiredFrom: string | null
  createdBy: string; createdAt: string; approvedBy: string | null; approvedAt: string | null; inUse: boolean; rowVersion: number }
const NATURE = { Internal: 'Mẫu nội bộ', Voucher: 'Mẫu chứng từ Thông tư 99', Statutory: 'Mẫu pháp định', Partner: 'Mẫu đối tác' }
const STATUS = { Draft: 'Nháp', Approved: 'Đã duyệt', Retired: 'Ngừng dùng' }
const PAGE = { auto: 'tự chọn chiều giấy', portrait: 'khổ dọc', landscape: 'khổ ngang' }
interface Logo { id: string; name: string; size: number; createdAt: string }
const LOGO_MAX = 300 * 1024
const base64 = (file: File) => new Promise<string>((ok, bad) => { const r = new FileReader(); r.onload = () => ok(String(r.result).split(',')[1] ?? ''); r.onerror = () => bad(new Error('Không đọc được tệp logo.')); r.readAsDataURL(file) })
interface Draft { id?: string; rowVersion?: number; kind: string; name: string; layout: PrintLayout }

/** Mẫu Phụ lục I in được bản trống của một loại bản in. */
const blanks = (kind: string) => VOUCHER_FORMS.filter(f => templateKind(f.no) === kind)

/** Danh mục mẫu in và cách trình bày riêng của công ty cho mẫu nội bộ. Nhãn, số liệu và mẫu pháp định không đổi được ở đây. */
export function PrintTemplates() {
  const [catalog, setCatalog] = useState<Entry[]>([])
  const [rows, setRows] = useState<Row[]>([])
  const [edit, setEdit] = useState<Draft | null>(null)
  const [preview, setPreview] = useState<PrintLayout | null>(null)
  const [blank, setBlank] = useState<string | null>(null)
  const [info, setInfo] = useState('')
  const canEdit = usePermission('catalog.manage'), canApprove = usePermission('period.lock')
  const { busy, error, run } = useAction()
  const load = useCallback(async () => { setCatalog(await get<Entry[]>('/print-templates/catalog')); setRows(await get<Row[]>('/print-templates')) }, [])
  useEffect(() => { run(load) }, [run, load])
  const act = (text: string, fn: () => Promise<unknown>) => run(async () => { await fn(); setInfo(text); await load() })
  const nameOf = (kind: string) => catalog.find(c => c.kind === kind)?.name ?? kind

  const approve = async (r: Row) => {
    const v = await askForm({ title: `Duyệt mẫu ${r.name}, phiên bản ${r.version}`, ok: 'Duyệt', note: 'Áp dụng cho chứng từ có ngày từ ngày này. Chứng từ có ngày trước đó vẫn in theo mẫu cũ. Mẫu đã duyệt không sửa được, muốn đổi thì nhân bản.',
      fields: [{ key: 'date', label: 'Áp dụng từ ngày', type: 'date', initial: today() }] })
    if (v) act(`Đã duyệt ${r.name}, áp dụng từ ${formatDate(v.date)}.`, () => post(`/print-templates/${r.id}/approve?rowVersion=${r.rowVersion}`, { date: v.date }))
  }
  const retire = async (r: Row) => {
    if (r.status === 'Draft') { if (await askConfirm(`Bỏ mẫu nháp ${r.name}`, 'Mẫu nháp chuyển sang ngừng dùng và vẫn còn trong lịch sử.', 'Bỏ mẫu')) act(`Đã bỏ mẫu nháp ${r.name}.`, () => post(`/print-templates/${r.id}/retire?rowVersion=${r.rowVersion}`, { date: null })); return }
    const v = await askForm({ title: `Ngừng dùng ${r.name}, phiên bản ${r.version}`, ok: 'Ngừng dùng', fields: [{ key: 'date', label: 'Ngừng dùng từ ngày', type: 'date', initial: today() }] })
    if (v) act(`Ngừng dùng ${r.name} từ ${formatDate(v.date)}.`, () => post(`/print-templates/${r.id}/retire?rowVersion=${r.rowVersion}`, { date: v.date }))
  }
  const standard = async (c: Entry) => {
    if (await askConfirm(`Về bản chuẩn: ${c.name}`, 'Ngừng mọi mẫu riêng đang áp dụng của loại này từ hôm nay. Chứng từ có ngày trước hôm nay vẫn in như cũ.', 'Về bản chuẩn')) act(`${c.name} dùng lại bản chuẩn từ hôm nay.`, () => post(`/print-templates/standard/${c.kind}`, {}))
  }
  const copy = (kind: string, from?: Row) => setEdit({ kind, name: from ? from.name : nameOf(kind), layout: from ? from.layout : STANDARD })

  return <>
    <ErrorBox error={error} />
    {info && !error && <div className="msg ok" role="status">{info}</div>}
    <section className="panel">
      <h3>Danh mục bản in</h3>
      <p className="muted">Mẫu nội bộ và mẫu chứng từ được đổi khổ giấy, cỡ chữ, logo, ô ký, chân trang và số liên. Số liệu, nhãn cột luôn giữ nguyên. Mẫu chứng từ trình bày theo Phụ lục I Thông tư 99/2025/TT-BTC; công ty tự đặt ô ký hoặc năm không theo Thông tư 99 thì bản in không ghi ký hiệu mẫu. Mẫu pháp định theo bộ TT99, TT133 đã nạp ở Báo cáo theo mẫu.</p>
      <div className="scroll"><table className="grid"><thead><tr><th>Bản in</th><th>Loại mẫu</th><th>Mở từ</th><th>Đang dùng</th><th>Ghi chú</th><th /></tr></thead>
        <tbody>{catalog.map(c => { const used = rows.find(r => r.kind === c.kind && r.inUse); return <tr key={c.kind}><td>{c.name}</td><td>{NATURE[c.nature]}</td><td>{c.where}</td>
          <td>{used ? `${used.name}, phiên bản ${used.version}` : c.nature === 'Statutory' ? 'Theo bộ mẫu đã nạp' : 'Bản chuẩn của phần mềm'}</td><td>{c.note}</td>
          <td>{blanks(c.kind).map(f => <button key={f.no} disabled={busy} onClick={() => setBlank(f.no)}>{`In mẫu trống ${f.no}`}</button>)}
            {c.customizable && canEdit && <button disabled={busy} onClick={() => copy(c.kind, used)}>Nhân bản để sửa</button>}
            {used && canApprove && <> <button disabled={busy} onClick={() => standard(c)}>Về bản chuẩn</button></>}</td></tr> })}</tbody></table></div>
    </section>
    <section className="panel">
      <h3>Mẫu riêng của công ty</h3>
      <div className="scroll"><table className="grid"><thead><tr><th>Bản in</th><th>Tên mẫu</th><th>Phiên bản</th><th>Trạng thái</th><th>Áp dụng</th><th>Trình bày</th><th>Người lập</th><th>Người duyệt</th><th /></tr></thead>
        <tbody>{rows.map(r => <tr key={r.id}><td>{nameOf(r.kind)}</td><td>{r.name}</td><td>{r.version}</td><td>{STATUS[r.status]}{r.inUse ? ', đang dùng' : ''}</td>
          <td>{r.effectiveFrom ? `từ ${formatDate(r.effectiveFrom)}${r.retiredFrom ? ` đến trước ${formatDate(r.retiredFrom)}` : ''}` : ''}</td>
          <td>{r.layout.paper}, {PAGE[r.layout.orientation]}, chữ {r.layout.fontSize.replace('.', ',')} pt, {r.layout.copies} liên{r.layout.logoId ? ', có logo' : ''}</td><td>{r.createdBy}</td><td>{r.approvedBy}</td>
          <td><button disabled={busy} onClick={() => setPreview(r.layout)}>In thử</button>{' '}
            {canEdit && r.status === 'Draft' && <><button disabled={busy} onClick={() => setEdit({ id: r.id, rowVersion: r.rowVersion, kind: r.kind, name: r.name, layout: r.layout })}>Sửa</button>{' '}</>}
            {canEdit && r.status !== 'Draft' && <><button disabled={busy} onClick={() => copy(r.kind, r)}>Nhân bản</button>{' '}</>}
            {canApprove && r.status === 'Draft' && <><button className="primary" disabled={busy} onClick={() => approve(r)}>Duyệt</button>{' '}</>}
            {r.status !== 'Retired' && (r.status === 'Draft' ? canEdit : canApprove) && <button disabled={busy} onClick={() => retire(r)}>{r.status === 'Draft' ? 'Bỏ nháp' : 'Ngừng dùng'}</button>}</td></tr>)}
          {rows.length === 0 && <tr><td colSpan={9} className="muted">Chưa có mẫu riêng, mọi bản in dùng bản chuẩn.</td></tr>}</tbody></table></div>
    </section>
    {edit && <Editor draft={edit} title={nameOf(edit.kind)} onPreview={setPreview} onClose={() => setEdit(null)} onSaved={() => { setEdit(null); act('Đã lưu mẫu nháp. Mẫu chỉ được áp dụng sau khi duyệt.', async () => { /* chỉ tải lại */ }) }} />}
    {blank && <FormJob no={blank} date={today()} onDone={() => setBlank(null)} />}
    {preview && <PrintJob onDone={() => setPreview(null)} load={() => loadSample(preview)} label="Bản in thử">{d => <Sample data={d} />}</PrintJob>}
  </>
}

function Editor({ draft, title, onPreview, onClose, onSaved }: { draft: Draft; title: string; onPreview: (l: PrintLayout) => void; onClose: () => void; onSaved: () => void }) {
  const [name, setName] = useState(draft.name)
  const [l, setL] = useState(draft.layout)
  const [font, setFont] = useState(draft.layout.fontSize.replace('.', ','))
  const [own, setOwn] = useState(!!draft.layout.signers)
  const [signers, setSigners] = useState<PrintSigner[]>(draft.layout.signers ?? [{ title: 'Người lập', note: 'Ký, họ tên' }, { title: 'Kế toán trưởng', note: 'Ký, họ tên' }])
  const [logos, setLogos] = useState<Logo[]>([])
  const { busy, error, setError, run } = useAction()
  useEffect(() => { run(async () => setLogos(await get<Logo[]>('/print-logos'))) }, [run])
  const addLogo = (file: File | undefined) => file && run(async () => {
    if (file.size > LOGO_MAX) throw new Error(`Tệp logo ${Math.ceil(file.size / 1024)} KB, tối đa ${LOGO_MAX / 1024} KB. Thu nhỏ ảnh rồi chọn lại.`)
    const added = await post<Logo>('/print-logos', { name: file.name.slice(0, 100), content: await base64(file) })
    setLogos(await get<Logo[]>('/print-logos')); set({ logoId: added.id })
  })
  const set = (p: Partial<PrintLayout>) => setL(x => ({ ...x, ...p }))
  const signer = (i: number, p: Partial<PrintSigner>) => setSigners(s => s.map((x, j) => (j === i ? { ...x, ...p } : x)))
  const result = (): PrintLayout => {
    const size = parseMoney(font)
    if (!size || Number(size) < 9 || Number(size) > 12) throw new Error('Cỡ chữ nội dung từ 9 đến 12 pt.')
    return { ...l, fontSize: size, signers: own ? signers : null }
  }
  const save = () => run(async () => {
    const body = { kind: draft.kind, name, layout: result() }
    if (draft.id) await put(`/print-templates/${draft.id}?rowVersion=${draft.rowVersion}`, body); else await post('/print-templates', body)
    onSaved()
  })
  return <Modal title={`${draft.id ? 'Sửa mẫu nháp' : 'Mẫu mới'}: ${title}`} busy={busy} onClose={onClose} footer={<><button disabled={busy} onClick={() => { try { onPreview(result()) } catch (e) { setError(e) } }}>In thử</button><button className="primary" disabled={busy || !name.trim()} onClick={save}>Lưu nháp</button></>}>
    <ErrorBox error={error} />
    <label>Tên mẫu <input maxLength={100} value={name} onChange={e => setName(e.target.value)} /></label>
    <div className="form-row">
      <label>Khổ giấy <select value={l.paper} onChange={e => set({ paper: e.target.value as PrintLayout['paper'] })}><option>A4</option><option>A5</option><option>A3</option></select></label>
      <label>Chiều giấy <select value={l.orientation} onChange={e => set({ orientation: e.target.value as PrintLayout['orientation'] })}><option value="auto">Tự chọn</option><option value="portrait">Dọc</option><option value="landscape">Ngang</option></select></label>
      <label>Cỡ chữ (9 đến 12 pt) <input style={{ width: 70 }} inputMode="decimal" value={font} onChange={e => setFont(e.target.value)} /></label>
      <label>Màu <select value={l.color} onChange={e => set({ color: e.target.value as PrintLayout['color'] })}><option value="mono">Đen trắng</option><option value="brand">Tiêu đề xanh đậm</option></select></label>
      <label>Số liên <select value={l.copies} onChange={e => set({ copies: Number(e.target.value) })}>{[1, 2, 3, 4, 5].map(n => <option key={n}>{n}</option>)}</select></label>
    </div>
    <div className="form-row">
      <label>Logo <select value={l.logoId ?? ''} onChange={e => set({ logoId: e.target.value || null })}><option value="">Không in logo</option>{logos.map(x => <option key={x.id} value={x.id}>{x.name}, thêm {formatDate(x.createdAt.slice(0, 10))}</option>)}</select></label>
      <label>Thêm tệp logo (PNG, JPEG, tối đa {LOGO_MAX / 1024} KB) <input type="file" accept="image/png,image/jpeg" disabled={busy} onChange={e => { addLogo(e.target.files?.[0]); e.target.value = '' }} /></label>
    </div>
    <p className="muted">Logo chỉ in trên mẫu nội bộ, không in trên báo cáo tài chính. Tệp đã thêm được giữ nguyên để chứng từ cũ in lại vẫn mang logo cũ.</p>
    <label className="check"><input type="checkbox" checked={l.showAddress} onChange={e => set({ showAddress: e.target.checked })} /> In địa chỉ công ty</label>
    <label className="check"><input type="checkbox" checked={l.showTaxCode} onChange={e => set({ showTaxCode: e.target.checked })} /> In mã số thuế</label>
    <label className="check"><input type="checkbox" checked={own} onChange={e => setOwn(e.target.checked)} /> Tự đặt các ô ký (bỏ chọn thì dùng ô ký chuẩn của từng bản in)</label>
    {own && signers.map((s, i) => <div key={i} className="form-row"><label>Chức danh <input maxLength={60} value={s.title} onChange={e => signer(i, { title: e.target.value })} /></label><label>Ghi chú dưới chức danh <input maxLength={80} value={s.note} onChange={e => signer(i, { note: e.target.value })} /></label>
      <button aria-label={`Bỏ ô ký ${i + 1}`} disabled={signers.length === 1} onClick={() => setSigners(x => x.filter((_, j) => j !== i))}>✕</button></div>)}
    {own && signers.length < 6 && <button onClick={() => setSigners(x => [...x, { title: '', note: 'Ký, họ tên' }])}>Thêm ô ký</button>}
    <label>Ghi chú chân trang <input maxLength={200} value={l.footer} onChange={e => set({ footer: e.target.value })} /></label>
  </Modal>
}
