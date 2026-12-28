import { useRef, useState } from 'react'
import { post, put, type Account } from './api'
import { askConfirm } from './ask'
import { EMPTY_STEP, RESULT_GROUP_VI, RULE_STATUS_VI, TEMPLATES, canSaveSet, copySteps, setBody, stepForms, type RuleSet, type SetForm, type StepForm } from './closingrules'
import { AccountSelect, ErrorBox } from './common'
import { useAction } from './hooks'
import { formatDate, today } from './money'
import { usePermission } from './perms'
import { useFormShortcuts } from './shortcuts'
import { confirmDiscard, useDraftGuard } from './unsaved'

const blank = (): SetForm => ({ code: 'KET-CHUYEN', from: today().slice(0, 4) + '-01-01', to: '', note: '', steps: [EMPTY_STEP] })

/** Bộ quy tắc kết chuyển: lập mới, nhân bản mọi bộ, sửa và xóa riêng bộ còn Nháp. Bộ đã kích hoạt là căn cứ của bút toán đã ghi nên không sửa được. */
export function ClosingSets({ sets, accounts, reload }: { sets: RuleSet[]; accounts: Account[]; reload: (msg: string) => Promise<void> }) {
  const allowed = usePermission('config.manage')
  const [form, setForm] = useState<SetForm>(blank)
  const [editing, setEditing] = useState<RuleSet | null>(null)
  const [note, setNote] = useState('')
  const [dirty, mark] = useDraftGuard(form)
  const { busy, error, run } = useAction()
  const heading = useRef<HTMLHeadingElement>(null)
  const patch = (p: Partial<SetForm>) => setForm(f => ({ ...f, ...p }))
  const setStep = (i: number, p: Partial<StepForm>) => patch({ steps: form.steps.map((x, j) => (j === i ? { ...x, ...p } : x)) })
  const fill = (next: SetForm, target: RuleSet | null, text: string) => { setForm(next); mark(next); setEditing(target); setNote(text); heading.current?.scrollIntoView({ block: 'nearest' }) }
  const lost = (missing: string[]) => (missing.length ? ` Tài khoản ${missing.join(', ')} không còn dùng để ghi sổ được, hãy chọn lại ở dòng đang để trống.` : '')

  const applyTemplate = async (key: string) => {
    const t = TEMPLATES.find(x => x.key === key)
    if (!t || !await confirmDiscard(form.steps.some(s => s.description || s.sourcePrefixes || s.targetId))) return
    patch({ steps: stepForms(accounts, t.steps).steps })
  }
  const copy = async (s: RuleSet) => {
    if (!await confirmDiscard(dirty)) return
    const c = copySteps(accounts, s)
    fill({ ...blank(), code: s.code, note: s.description ?? '', steps: c.steps }, null, `Đã điền các bước của ${s.code} phiên bản ${s.version}. Lưu sẽ tạo phiên bản mới, bộ gốc giữ nguyên; đổi mã nếu muốn một bộ riêng.${lost(c.missing)}`)
  }
  const edit = async (s: RuleSet) => {
    if (!await confirmDiscard(dirty)) return
    const c = copySteps(accounts, s)
    fill({ code: s.code, from: s.effectiveFrom, to: s.effectiveTo ?? '', note: s.description ?? '', steps: c.steps }, s, lost(c.missing).trim())
  }
  const stop = async () => { if ((editing || dirty) && await confirmDiscard(dirty)) fill(blank(), null, '') }
  const remove = async (s: RuleSet) => {
    if (!await askConfirm(`Xóa nháp ${s.code} phiên bản ${s.version}?`, 'Bản nháp chưa kích hoạt nên chưa có bút toán nào dùng tới. Xóa rồi không lấy lại được; nhật ký vẫn ghi người xóa và nội dung.', 'Xóa nháp', true)) return
    await run(async () => {
      await post(`/closing/rule-sets/${s.id}/discard`, { fingerprint: s.fingerprint })
      if (editing?.id === s.id) fill(blank(), null, '')
      await reload(`Đã xóa bản nháp ${s.code} phiên bản ${s.version}.`)
    })
  }
  const activate = (s: RuleSet) => run(async () => {
    if (editing?.id === s.id && dirty) throw new Error('Bộ này đang sửa dở ở bên dưới. Hãy lưu hoặc bỏ phần sửa trước khi kích hoạt.')
    await post(`/closing/rule-sets/${s.id}/activate`, { fingerprint: s.fingerprint })
    if (editing?.id === s.id) fill(blank(), null, '')
    await reload(`Đã kích hoạt ${s.code} phiên bản ${s.version}.`)
  })
  const valid = canSaveSet(form)
  const save = () => run(async () => {
    if (!valid) throw new Error('Mỗi bước cần đủ diễn giải, tài khoản nguồn và tài khoản đích; ngày hết hiệu lực không được trước ngày bắt đầu.')
    const body = setBody(accounts, form)
    if (editing) await put(`/closing/rule-sets/${editing.id}`, { ...body, fingerprint: editing.fingerprint })
    else await post('/closing/rule-sets', body)
    const text = editing ? `Đã sửa bản nháp ${editing.code} phiên bản ${editing.version}.` : 'Đã lưu bộ quy tắc ở trạng thái Nháp. Kiểm tra rồi bấm "Kích hoạt" để dùng.'
    fill(blank(), null, '')
    await reload(text)
  })
  const addStep = () => setForm(f => ({ ...f, steps: [...f.steps, EMPTY_STEP] }))
  // Nhóm báo cáo của bộ đã kích hoạt: chỉ dùng cho báo cáo kết quả theo bộ phận nên sửa được mà không lập phiên bản mới.
  const [grouping, setGrouping] = useState<{ id: string; groups: string[] } | null>(null)
  const saveGroups = () => grouping && run(async () => { await put(`/closing/rule-sets/${grouping.id}/result-groups`, { groups: grouping.groups.map(g => g || null) }); setGrouping(null); await reload('Đã lưu nhóm báo cáo. Báo cáo kết quả theo bộ phận dùng nhóm mới ngay.') })
  useFormShortcuts({ save, addLine: addStep, close: stop, busy, off: !allowed })

  return (
    <section className="panel" data-section="closing">
      <h3>Bút toán kết chuyển cuối kỳ</h3>
      <p className="muted">Mỗi bước chuyển số dư các tài khoản nguồn (nhập đầu số, cách nhau dấu phẩy) sang một tài khoản đích. Bước có thể khai thêm tài khoản nhận khi số dư thuần là dư Nợ, ví dụ 413: lãi về 515, lỗ về 635; bước này phải đứng trước bước kết chuyển 515, 635. Bộ quy tắc có phiên bản; chỉ một bộ đang hiệu lực cho mỗi mã.
        Sau khi kích hoạt, tạo chứng từ kết chuyển từng kỳ ở Tổng hợp &amp; Tài chính → Kỳ kế toán.</p>
      <ErrorBox error={error} />
      <div className="scroll"><table className="grid"><thead><tr><th>Mã</th><th>Phiên bản</th><th>Trạng thái</th><th>Hiệu lực</th><th>Các bước</th><th /></tr></thead><tbody>
        {sets.length === 0 && <tr><td colSpan={6} className="muted">Chưa có bộ quy tắc kết chuyển.</td></tr>}
        {sets.map(s => { const name = `${s.code} phiên bản ${s.version}`
          return <tr key={s.id}><td>{s.code}</td><td className="num">{s.version}</td><td>{RULE_STATUS_VI[s.status] ?? s.status}</td><td>{formatDate(s.effectiveFrom)}{s.effectiveTo && ` đến ${formatDate(s.effectiveTo)}`}</td>
            <td style={{ whiteSpace: 'normal' }}>{s.steps.map(x => <div key={x.sequence}>{x.sequence}. {x.description}: {x.sourcePrefixes} → {x.targetAccountCode}{x.debitTargetAccountCode && ` (dư Nợ thuần → ${x.debitTargetAccountCode})`}<span className="muted"> · {x.resultGroup ? RESULT_GROUP_VI[x.resultGroup] ?? x.resultGroup : 'chưa phân loại'}</span></div>)}
              {grouping?.id === s.id && <div className="form-row" aria-label={`Nhóm báo cáo ${name}`}>{s.steps.map((x, i) => <label key={x.sequence}>{x.sequence}. {x.description}<GroupSelect value={grouping.groups[i]} onChange={v => setGrouping({ ...grouping, groups: grouping.groups.map((g, j) => (j === i ? v : g)) })} label={`Nhóm báo cáo bước ${x.sequence}`} /></label>)}
                <button className="primary" disabled={busy} onClick={saveGroups}>Lưu nhóm báo cáo</button><button disabled={busy} onClick={() => setGrouping(null)}>Thôi</button></div>}</td>
            <td>{allowed && <>
              {s.status === 'Draft' && <><button className="primary" disabled={busy} onClick={() => activate(s)} aria-label={`Kích hoạt ${name}`}>Kích hoạt</button>{' '}
                <button disabled={busy} onClick={() => edit(s)} aria-label={`Sửa ${name}`}>Sửa</button>{' '}</>}
              <button disabled={busy} onClick={() => copy(s)} aria-label={`Nhân bản ${name}`}>Nhân bản</button>{' '}
              {s.status !== 'Draft' && <button disabled={busy} onClick={() => setGrouping({ id: s.id, groups: s.steps.map(x => x.resultGroup ?? '') })} aria-label={`Khai nhóm báo cáo ${name}`}>Khai nhóm báo cáo</button>}
              {s.status === 'Draft' && <>{' '}<button disabled={busy} onClick={() => remove(s)} aria-label={`Xóa nháp ${name}`}>Xóa</button></>}</>}</td></tr> })}
      </tbody></table></div>

      {!allowed ? <p className="muted">Lập, nhân bản, sửa, xóa và kích hoạt bộ quy tắc cần quyền thiết lập (config.manage). Người quản trị hệ thống cấp quyền này ở màn Quản trị.</p> : <>
        <h4 ref={heading}>{editing ? `Sửa bản nháp ${editing.code} phiên bản ${editing.version}` : 'Tạo bộ quy tắc mới'}</h4>
        {note && <div className="msg">{note}</div>}
        <div className="form-row">
          <label>Mã bộ quy tắc <input value={form.code} disabled={!!editing} onChange={e => patch({ code: e.target.value.toUpperCase() })} /></label>
          <label>Hiệu lực từ <input type="date" value={form.from} onChange={e => patch({ from: e.target.value })} /></label>
          <label>Đến ngày (không bắt buộc) <input type="date" value={form.to} onChange={e => patch({ to: e.target.value })} /></label>
          <label style={{ flex: 1 }}>Ghi chú <input value={form.note} onChange={e => patch({ note: e.target.value })} /></label>
          <label>Điền từ mẫu gợi ý <select value="" onChange={e => applyTemplate(e.target.value)}><option value="">— chọn mẫu —</option>
            {TEMPLATES.map(t => <option key={t.key} value={t.key}>{t.label}</option>)}</select></label>
        </div>
        <p className="muted">Mẫu chỉ điền sẵn biểu mẫu để bạn sửa. Hãy đối chiếu mã tài khoản với chế độ kế toán công ty đang áp dụng (TT99, TT133 hay TT200) trước khi lưu.</p>
        <div className="scroll"><table className="grid"><thead><tr><th>Diễn giải</th><th>TK nguồn (đầu số)</th><th>TK đích</th><th>TK đích khi dư Nợ (không bắt buộc)</th><th title="Dùng cho báo cáo kết quả theo bộ phận; không đổi bút toán kết chuyển">Nhóm báo cáo</th><th /></tr></thead><tbody>
          {form.steps.map((s, i) => <tr key={i}>
            <td><input aria-label="Diễn giải" value={s.description} onChange={e => setStep(i, { description: e.target.value })} style={{ width: '100%', minWidth: 200 }} /></td>
            <td><input aria-label="TK nguồn" value={s.sourcePrefixes} placeholder="VD: 511,515,711" onChange={e => setStep(i, { sourcePrefixes: e.target.value })} /></td>
            <td><AccountSelect accounts={accounts} value={s.targetId} onChange={v => setStep(i, { targetId: v })} ariaLabel="TK đích" /></td>
            <td><AccountSelect accounts={accounts} value={s.debitTargetId} onChange={v => setStep(i, { debitTargetId: v })} ariaLabel="TK đích khi dư Nợ" /></td>
            <td><GroupSelect value={s.group} onChange={v => setStep(i, { group: v })} label="Nhóm báo cáo" /></td>
            <td><button disabled={form.steps.length === 1} onClick={() => patch({ steps: form.steps.filter((_, j) => j !== i) })}>Xóa</button></td></tr>)}
        </tbody></table></div>
        <div className="form-row" style={{ marginTop: 8 }}>
          <button onClick={addStep}>Thêm bước</button>
          <button className="primary" disabled={busy || !valid} onClick={save}>{editing ? 'Lưu bản nháp đã sửa' : 'Lưu bộ quy tắc (Nháp)'}</button>
          {(editing || dirty) && <button disabled={busy} onClick={stop}>{editing ? 'Thôi sửa' : 'Xóa trắng biểu mẫu'}</button>}
        </div></>}
    </section>
  )
}

/** Chọn nhóm báo cáo kết quả cho một bước kết chuyển; trống là chưa phân loại. */
function GroupSelect({ value, onChange, label }: { value: string; onChange: (v: string) => void; label: string }) {
  return <select aria-label={label} value={value} onChange={e => onChange(e.target.value)}><option value="">— chưa phân loại —</option>
    {Object.entries(RESULT_GROUP_VI).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select>
}
