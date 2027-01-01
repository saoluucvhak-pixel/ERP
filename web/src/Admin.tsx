import { useCallback, useEffect, useState } from 'react'
import { get, post, put } from './api'
import { effectivePermissions, grantEffect, revokeEffect, type PermissionModule } from './access'
import { roleSetupNote } from './openingaccess'
import { askConfirm, askForm, askText } from './ask'
import { DatabaseChoice } from './DatabaseChoice'
import { ErrorBox } from './common'
import { useAction } from './hooks'
import { formatDate, formatMoney, localDay } from './money'
import { SmartFilter } from './SmartFilter'
import { useFilterState } from './filterstate'
import { usePermission } from './perms'
import { RolesEditor } from './Roles'
import { LoginSettings, type AccessInfo } from './LoginSettings'
import { RemoteAccess } from './RemoteAccess'
import { TwoFactorPanel } from './TwoFactor'
import { IntegrationStatus } from './IntegrationStatus'
import { ageText, issueLabel, originLabel, restoreChoice, rowState, type BackupIssue, type BackupRow } from './backupstatus'

interface Me { id: string; userName: string; fullName: string; isSystemAdmin: boolean }
interface Grant { companyId: string; companyCode: string; roleCode: string; roleName: string }
interface UserRow { id: string; userName: string; fullName: string; isActive: boolean; isSystemAdmin: boolean; lockedUntil: string | null; grants: Grant[]; hasTotp?: boolean }
interface RoleRow { code: string; name: string; permissions: string[] }
interface Company { id: string; code: string; name: string; requireDistinctApprover: boolean; taxCode?: string | null; address?: string | null }
interface Verification { fileName: string; integrity: string; systemAuditChainOk: boolean; isValid: boolean; restoredPath: string | null; restoredDatabase: string | null; restoredAttachmentsPath: string | null; attachmentCount: number; missingAttachments: number
  databaseValid: boolean; attachmentStatus: string; recoveryReady: boolean; issues: BackupIssue[]; issueCount: number; rescueOnly: boolean; restoreState: string | null; restoreProblem: string | null; pendingAttachmentsPath: string | null
  companies: { companyCode: string; vouchers: number; journalEntries: number; brokenAuditSeq: number | null; attachmentsExpected: number; attachmentsOk: number; attachmentsWithProblems: number }[] }
/** Dữ liệu nhật ký lưu tiếng Việt dạng \u00F4…; khi hiện thì trả về chữ đọc được. Nội dung lưu và mã băm giữ nguyên. */
const readable = (json: string | null) => (json ?? '').replace(/\\u([0-9a-fA-F]{4})/g, (raw, hex: string) => (parseInt(hex, 16) >= 0x80 ? String.fromCharCode(parseInt(hex, 16)) : raw))
interface AuditRow { seq: number; at: string; userName: string | null; device: string | null; action: string; entityType: string; entityId: string | null; result: string; dataJson: string | null }

export function AdminView() {
  const [me, setMe] = useState<Me | null>(null)
  const [rev, setRev] = useState(0)
  const audit = usePermission('audit.view')
  useEffect(() => { get<Me>('/me').then(setMe).catch(() => setMe(null)) }, [])
  return (
    <>
      <div className="toolbar"><h2>Quản trị</h2></div>
      {me?.isSystemAdmin && <IntegrationStatus />}
      {me?.isSystemAdmin && <TwoFactorPanel admin />}
      {me?.isSystemAdmin && <LoginSettings />}
      {me?.isSystemAdmin && <Regimes onChange={() => setRev(r => r + 1)} />}
      {me?.isSystemAdmin && <Companies reload={rev} onChange={() => setRev(r => r + 1)} />}
      {me?.isSystemAdmin && <Users me={me} reload={rev} />}
      {me?.isSystemAdmin && <Backups />}
      {me?.isSystemAdmin && <DatabaseChoice />}
      {me?.isSystemAdmin && <RemoteAccess />}
      {audit && <AuditLog />}
    </>
  )
}

interface LegalSourceRow { ruleGroup: string; documentNo: string; issuedDate: string | null; article: string | null; url: string | null }
interface RegimeVersion { id: string; regime: string; regimeName: string; version: string; effectiveFrom: string; effectiveTo: string | null; status: string
  verificationNote: string | null; verifiedAt: string | null; sources: LegalSourceRow[] }

const REGIME_133 = [['Phạm vi, lựa chọn chế độ', 'Điều 2, Điều 3'], ['Hệ thống tài khoản', 'Điều 11–68, Phụ lục 1'], ['Báo cáo tài chính', 'Điều 69–83, Phụ lục 2'],
  ['Chứng từ kế toán', 'Điều 84–87, Phụ lục 3'], ['Sổ kế toán', 'Điều 88–90, Phụ lục 4']]

const EMPTY_SOURCE: LegalSourceRow = { ruleGroup: '', documentNo: '', issuedDate: '', article: '', url: '' }

/** Chế độ kế toán: phiên bản + căn cứ pháp lý; chỉ xác minh sau khi đối chiếu văn bản gốc (docs/07). */
function Regimes({ onChange }: { onChange: () => void }) {
  const [list, setList] = useState<RegimeVersion[]>([])
  const [f, setF] = useState({ regimeCode: '', regimeName: '', versionCode: '', effectiveFrom: '', effectiveTo: '' })
  const [sources, setSources] = useState<LegalSourceRow[]>([{ ...EMPTY_SOURCE }])
  const [notes, setNotes] = useState<Record<string, string>>({})
  const [info, setInfo] = useState('')
  const { busy, error, run } = useAction()
  const load = useCallback(() => run(async () => setList(await get<RegimeVersion[]>('/admin/regime-versions'))), [run])
  useEffect(() => { load() }, [load])
  const src = (i: number, k: keyof LegalSourceRow, v: string) => setSources(s => s.map((x, j) => (j === i ? { ...x, [k]: v } : x)))
  const validSources = sources.filter(s => s.ruleGroup.trim() && s.documentNo.trim())
  return (
    <section className="panel" data-section="regimes">
      <h3>Chế độ kế toán</h3>
      <ErrorBox error={error} />
      {info && !error && <div className="msg ok">{info}</div>}
      <table className="grid"><thead><tr><th>Chế độ</th><th>Phiên bản</th><th>Hiệu lực</th><th>Căn cứ</th><th>Trạng thái</th></tr></thead>
        <tbody>{list.map(r => <tr key={r.id}>
          <td>{r.regime} – {r.regimeName}</td><td>{r.version}</td><td>{formatDate(r.effectiveFrom)}{r.effectiveTo ? ` → ${formatDate(r.effectiveTo)}` : ''}</td>
          <td>{r.sources.map((s, i) => <div key={i}>{s.ruleGroup}: {s.documentNo}{s.article ? `, ${s.article}` : ''}{s.issuedDate ? ` (${s.issuedDate})` : ''}</div>)}</td>
          <td>{r.status === 'Verified'
            ? <span>Đã xác minh {formatDate(localDay(r.verifiedAt))} — {r.verificationNote}</span>
            : <div className="form-row"><span className="muted">CHƯA xác minh</span>
              <input aria-label={`Nội dung xác minh ${r.version}`} placeholder="Người đối chiếu, văn bản gốc, phạm vi" value={notes[r.id] ?? ''}
                onChange={e => setNotes(n => ({ ...n, [r.id]: e.target.value }))} style={{ minWidth: 260 }} />
              <button disabled={busy || !(notes[r.id] ?? '').trim()} onClick={() => run(async () => {
                await post(`/admin/regime-versions/${r.id}/verify`, { note: notes[r.id] }); setInfo(`Đã ghi nhận xác minh ${r.regime} ${r.version}.`); await load(); onChange()
              })}>Xác minh</button></div>}</td></tr>)}</tbody></table>
      <h4>Khai báo phiên bản mới</h4>
      <div className="form-row">
        <label>Mã chế độ <input value={f.regimeCode} onChange={e => setF(x => ({ ...x, regimeCode: e.target.value.toUpperCase() }))} /></label>
        <label style={{ flex: 1 }}>Tên chế độ <input value={f.regimeName} onChange={e => setF(x => ({ ...x, regimeName: e.target.value }))} /></label>
        <label>Mã phiên bản <input value={f.versionCode} onChange={e => setF(x => ({ ...x, versionCode: e.target.value }))} /></label>
        <label>Hiệu lực từ <input type="date" value={f.effectiveFrom} onChange={e => setF(x => ({ ...x, effectiveFrom: e.target.value }))} /></label>
        <label>đến <input type="date" value={f.effectiveTo} onChange={e => setF(x => ({ ...x, effectiveTo: e.target.value }))} /></label>
      </div>
      {sources.map((s, i) => <div className="form-row" key={i}>
        <label>Nhóm quy định <input value={s.ruleGroup} onChange={e => src(i, 'ruleGroup', e.target.value)} placeholder="VD: Hệ thống tài khoản" /></label>
        <label>Số văn bản <input value={s.documentNo} onChange={e => src(i, 'documentNo', e.target.value)} /></label>
        <label>Ngày ban hành <input type="date" value={s.issuedDate ?? ''} onChange={e => src(i, 'issuedDate', e.target.value)} /></label>
        <label>Điều / phụ lục <input value={s.article ?? ''} onChange={e => src(i, 'article', e.target.value)} /></label>
        <label style={{ flex: 1 }}>Đường dẫn văn bản <input value={s.url ?? ''} onChange={e => src(i, 'url', e.target.value)} /></label>
        {sources.length > 1 && <button onClick={() => setSources(x => x.filter((_, j) => j !== i))}>Bỏ</button>}
      </div>)}
      <div className="toolbar">
        <button title="Chỉ điền sẵn biểu mẫu; xem lại rồi tự bấm Khai báo, xác minh là bước riêng" onClick={() => {
          setF({ regimeCode: 'TT99', regimeName: 'Chế độ kế toán doanh nghiệp (Thông tư 99/2025/TT-BTC)', versionCode: '2025', effectiveFrom: '2026-01-01', effectiveTo: '' })
          setSources([['Hệ thống tài khoản', 'Điều 11, Phụ lục II'], ['Báo cáo tài chính', 'Điều 14–27, Phụ lục IV'], ['Chứng từ kế toán', 'Điều 8–10, Phụ lục I'],
            ['Sổ kế toán', 'Điều 12–13, Phụ lục III']].map(([ruleGroup, article]) => ({ ruleGroup, documentNo: '99/2025/TT-BTC', issuedDate: '2025-10-27', article, url: '' })))
        }}>Điền sẵn TT 99/2025</button>
        <button title="Chỉ điền sẵn biểu mẫu; xem lại rồi tự bấm Khai báo, xác minh là bước riêng" onClick={() => {
          setF({ regimeCode: 'TT133', regimeName: 'Chế độ kế toán doanh nghiệp nhỏ và vừa (Thông tư 133/2016/TT-BTC)', versionCode: '2016', effectiveFrom: '2017-01-01', effectiveTo: '' })
          setSources(REGIME_133.map(([ruleGroup, article]) => ({ ruleGroup, documentNo: '133/2016/TT-BTC', issuedDate: '2016-08-26', article, url: '' })))
        }}>Điền sẵn TT 133/2016</button>
        <button onClick={() => setSources(x => [...x, { ...EMPTY_SOURCE }])}>+ Căn cứ pháp lý</button>
        <button className="primary" disabled={busy || !f.regimeCode || !f.regimeName || !f.versionCode || !f.effectiveFrom || validSources.length === 0} onClick={() => run(async () => {
          await post('/admin/regime-versions', { ...f, effectiveTo: f.effectiveTo || null,
            sources: validSources.map(s => ({ ...s, issuedDate: s.issuedDate || null, article: s.article || null, url: s.url || null })) })
          setInfo(`Đã khai báo ${f.regimeCode} ${f.versionCode} (chưa xác minh).`)
          setF({ regimeCode: '', regimeName: '', versionCode: '', effectiveFrom: '', effectiveTo: '' }); setSources([{ ...EMPTY_SOURCE }]); await load(); onChange()
        })}>Khai báo</button>
      </div>
      <p className="muted">Phiên bản mới luôn ở trạng thái CHƯA xác minh. Chỉ bấm Xác minh khi đã đối chiếu văn bản gốc và có người chịu trách nhiệm ký xác nhận.</p>
    </section>
  )
}

/** reload: changes when a regime version was added / verified elsewhere; onChange: a company was created (refresh the grant form). */
function Companies({ reload, onChange }: { reload: number; onChange: () => void }) {
  const [list, setList] = useState<Company[]>([])
  const [regimes, setRegimes] = useState<RegimeVersion[]>([])
  const [f, setF] = useState({ code: '', name: '', taxCode: '', functionalCurrency: 'VND', regimeVersionId: '' })
  const [info, setInfo] = useState('')
  // Chủ sở hữu làm một mình: tạo công ty xong thì tự xác nhận nhận đủ quyền. Hệ thống nhiều người không có lựa chọn này.
  const [solo, setSolo] = useState(false)
  const [owner, setOwner] = useState({ full: false, selfApproval: false })
  const { busy, error, run } = useAction()
  const load = useCallback(() => run(async () => { setList(await get<Company[]>('/admin/companies')); setSolo((await get<AccessInfo>('/admin/access-mode')).solo && (await get<UserRow[]>('/admin/users')).filter(u => u.isActive).length === 1); setRegimes(await get<RegimeVersion[]>('/admin/regime-versions')) }), [run])
  useEffect(() => { load() }, [load, reload])
  const editProfile = async (c: Company) => {
    const v = await askForm({ title: `Hồ sơ công ty ${c.code}`, ok: 'Lưu', note: 'Tên, mã số thuế, địa chỉ in ở đầu chứng từ và báo cáo. Chứng từ đã ghi sổ giữ thông tin lúc ghi sổ khi in lại.', fields: [
      { key: 'name', label: 'Tên công ty', initial: c.name }, { key: 'taxCode', label: 'Mã số thuế', initial: c.taxCode ?? '', optional: true }, { key: 'address', label: 'Địa chỉ', initial: c.address ?? '', optional: true }] })
    if (v) run(async () => { await put(`/admin/companies/${c.id}`, { name: v.name, taxCode: v.taxCode || null, address: v.address || null }); await load(); onChange(); setInfo(`Đã lưu hồ sơ công ty ${c.code}.`) })
  }
  return (
    <section className="panel" data-section="companies">
      <h3>Công ty</h3>
      <ErrorBox error={error} />
      {info && !error && <div className="msg ok">{info}</div>}
      <table className="grid"><thead><tr><th>Mã</th><th>Tên công ty</th><th>Mã số thuế</th><th>Địa chỉ</th><th /></tr></thead>
        <tbody>{list.map(c => <tr key={c.id}><td>{c.code}</td><td>{c.name}</td><td>{c.taxCode}</td><td>{c.address ?? <span className="muted">chưa khai</span>}</td><td><button disabled={busy} onClick={() => editProfile(c)}>Sửa hồ sơ</button></td></tr>)}</tbody></table>
      <div className="form-row" style={{ marginTop: 8 }}>
        <label>Mã <input value={f.code} onChange={e => setF(x => ({ ...x, code: e.target.value.toUpperCase() }))} /></label>
        <label style={{ flex: 1 }}>Tên công ty <input value={f.name} onChange={e => setF(x => ({ ...x, name: e.target.value }))} /></label>
        <label>Mã số thuế <input value={f.taxCode} onChange={e => setF(x => ({ ...x, taxCode: e.target.value }))} /></label>
        <label>Đồng tiền hạch toán <select value={f.functionalCurrency} onChange={e => setF(x => ({ ...x, functionalCurrency: e.target.value }))}><option>VND</option><option>USD</option></select></label>
        <label>Chế độ kế toán <select value={f.regimeVersionId} onChange={e => setF(x => ({ ...x, regimeVersionId: e.target.value }))}><option value="">—</option>
          {regimes.map(r => <option key={r.id} value={r.id}>{r.regime} {r.version} (từ {formatDate(r.effectiveFrom)}{r.status === 'Verified' ? ', đã xác minh' : ', CHƯA xác minh'})</option>)}</select></label>
        <button disabled={busy || !f.code || !f.name || !f.regimeVersionId} onClick={() => run(async () => {
          const created = await post<{ id: string }>('/admin/companies', { ...f, taxCode: f.taxCode || null })
          const code = f.code
          // Công ty đã có: xóa ô nhập trước, để lỗi ở bước cấp quyền không khiến bấm lại và tạo công ty trùng.
          setF({ code: '', name: '', taxCode: '', functionalCurrency: 'VND', regimeVersionId: '' }); await load(); onChange()
          if (solo && owner.full) await post(`/admin/companies/${created.id}/solo-owner`, { allowSelfApproval: owner.selfApproval })
          setInfo(solo && owner.full ? `Đã tạo công ty ${code} và cấp đủ quyền cho bạn. Bấm "Chọn công ty" để vào làm việc.` : `Đã tạo công ty ${code}. Cấp vai trò cho người dùng ở phần dưới.`)
          setOwner({ full: false, selfApproval: false }); onChange()
        })}>Tạo công ty</button>
      </div>
      {solo && <fieldset className="plain"><legend>Tôi làm một mình ở công ty này</legend>
        <label className="inline"><input type="checkbox" checked={owner.full} onChange={e => setOwner({ full: e.target.checked, selfApproval: e.target.checked && owner.selfApproval })} /> Cấp cho tôi đủ quyền nghiệp vụ của công ty mới (lập, duyệt, ghi sổ, đảo, khóa và mở kỳ, lương, xuất dữ liệu). Quyền này chỉ áp dụng cho công ty vừa tạo.</label>
        <label className="inline"><input type="checkbox" disabled={!owner.full} checked={owner.selfApproval} onChange={e => setOwner(o => ({ ...o, selfApproval: e.target.checked }))} /> Cho phép tôi tự duyệt và ghi sổ chứng từ do chính tôi lập. Mỗi bước vẫn phải bấm riêng, nhật ký ghi đúng tên tôi.</label>
        {owner.full && !owner.selfApproval && <p className="muted">Không chọn ô thứ hai thì chứng từ bạn lập phải chờ một người khác duyệt.</p>}
      </fieldset>}
      {regimes.length === 0 && <p className="muted">Chưa có phiên bản chế độ kế toán nào — cần khai báo (kèm căn cứ pháp lý) trước khi tạo công ty.</p>}
    </section>
  )
}

function Users({ me, reload }: { me: Me; reload: number }) {
  const [users, setUsers] = useState<UserRow[]>([])
  const [roles, setRoles] = useState<RoleRow[]>([])
  const [companies, setCompanies] = useState<Company[]>([])
  const [catalog, setCatalog] = useState<PermissionModule[]>([])
  const [shown, setShown] = useState<string | null>(null)   // người đang xem quyền thực tế
  const [form, setForm] = useState({ userName: '', fullName: '', password: '' })
  const [grant, setGrant] = useState({ userId: '', companyId: '', roleCode: '' })
  const [info, setInfo] = useState('')
  const { busy, error, run } = useAction()
  const load = useCallback(() => run(async () => {
    setUsers(await get<UserRow[]>('/admin/users'))
    setRoles(await get<RoleRow[]>('/admin/roles'))
    setCompanies(await get<Company[]>('/admin/companies'))
    setCatalog(await get<PermissionModule[]>('/admin/permission-catalog'))
  }), [run])
  useEffect(() => { load() }, [load, reload])   // a company created above must appear in the grant form at once
  const act = (fn: () => Promise<unknown>, msg: string) => run(async () => { await fn(); setInfo(msg); await load() })
  const list = (xs: string[]) => xs.length ? xs.join(', ') : 'không có'
  const revoke = async (u: UserRow, g: Grant) => {
    const e = revokeEffect(u.grants, g, roles, catalog)
    const reason = await askText(`Lý do thu hồi ${g.roleName} của ${u.userName} tại ${g.companyCode}:`, '', { note: `Mất quyền: ${list(e.lost)}.${e.kept.length ? `\nVẫn còn nhờ vai trò khác: ${list(e.kept)}.` : ''}` })
    if (reason) act(() => post(`/admin/users/${u.id}/revoke`, { companyId: g.companyId, roleCode: g.roleCode, reason }), 'Đã thu hồi quyền.')
  }
  // Người thứ hai vào hệ thống: quản trị rà chính sách tự duyệt trước; phần mềm không tự đổi chính sách.
  const createUser = async () => {
    const selfApproval = companies.filter(c => !c.requireDistinctApprover)
    if (users.filter(u => u.isActive).length === 1 && selfApproval.length > 0 && !await askForm({ title: 'Thêm người dùng thứ hai', ok: 'Đã rà, tạo người dùng',
      note: `Công ty ${selfApproval.map(c => c.code).join(', ')} đang cho một người vừa lập vừa duyệt. Nên bật "người lập khác người duyệt" ở Thiết lập → Quy trình duyệt, và xem lại chứng từ đang chờ duyệt.\nNgười mới chưa có quyền gì cho tới khi được cấp vai trò. Chính sách hiện tại giữ nguyên cho tới khi bạn đổi.` })) return
    run(async () => {
      const u = await post<{ id: string }>('/admin/users', form)
      setInfo(`Đã tạo người dùng ${form.userName}. Lần đăng nhập đầu người này phải tự đổi mật khẩu. Người này chưa có quyền: chọn công ty và vai trò ở phần dưới rồi bấm Cấp.`)
      setForm({ userName: '', fullName: '', password: '' }); setGrant({ userId: u.id, companyId: '', roleCode: '' }); await load()
    })
  }
  const target = users.find(u => u.id === grant.userId)
  const gains = target && grant.companyId && grant.roleCode ? grantEffect(target.grants, grant.companyId, grant.roleCode, roles, catalog) : null
  const viewed = users.find(u => u.id === shown)
  // Rà soát đợt 23, phương án 1: quyền gộp mọi vai trò tại một công ty; báo vai trò phối hợp khi quản trị công ty đứng riêng hoặc kế toán thiếu quyền mở năm.
  const codesAt = (grants: UserRow['grants'], companyId: string) => new Set(effectivePermissions(grants, companyId, roles, catalog).flatMap(m => m.permissions.map(p => p.code)))
  const afterGrant = target && grant.companyId && grant.roleCode
    ? roleSetupNote(new Set([...codesAt(target.grants, grant.companyId), ...(roles.find(r => r.code === grant.roleCode)?.permissions ?? [])])) : null

  return (
    <section className="panel" data-section="users" id="user-admin">
      <h3>Người dùng & phân quyền</h3>
      <ErrorBox error={error} />
      {info && !error && <div className="msg ok">{info}</div>}
      <div className="scroll"><table className="grid"><thead><tr><th>Tên đăng nhập</th><th>Họ tên</th><th>Trạng thái</th><th>Vai trò theo công ty</th><th>Thao tác</th></tr></thead>
        <tbody>{users.map(u => <tr key={u.id}>
          <td>{u.userName}{u.isSystemAdmin && <span className="muted"> · quản trị hệ thống</span>}</td><td>{u.fullName}</td>
          <td>{u.isActive ? (u.lockedUntil ? `Tạm khóa đến ${new Date(u.lockedUntil).toLocaleTimeString()}` : 'Hoạt động') : 'Đã khóa'}{u.hasTotp && <span className="muted"> · có mã xác thực</span>}</td>
          <td>{u.grants.map(g => <div key={g.companyId + g.roleCode}>{g.companyCode}: {g.roleName}
            <button disabled={busy} style={{ marginLeft: 6 }} onClick={() => revoke(u, g)}>Thu hồi</button></div>)}</td>
          <td style={{ display: 'flex', gap: 6 }}>
            {u.grants.length > 0 && <button aria-expanded={shown === u.id} onClick={() => setShown(x => (x === u.id ? null : u.id))}>Quyền thực tế</button>}
            {u.id !== me.id && <button disabled={busy} onClick={async () => { const reason = await askText(u.isActive ? 'Lý do khóa tài khoản:' : 'Lý do mở khóa:')
              if (reason) act(() => post(`/admin/users/${u.id}/active`, { active: !u.isActive, reason }), u.isActive ? 'Đã khóa tài khoản và đóng mọi phiên.' : 'Đã mở khóa.') }}>{u.isActive ? 'Khóa' : 'Mở khóa'}</button>}
            <button disabled={busy} onClick={async () => { const p = await askText(`Mật khẩu tạm cho ${u.userName}`, '', { type: 'password', note: 'Giao trực tiếp cho người dùng; lần đăng nhập tới người dùng phải đổi mật khẩu rồi mới làm việc được.' })
              if (p) act(() => post(`/admin/users/${u.id}/reset-password`, { newPassword: p }), 'Đã đặt lại mật khẩu và đóng các phiên.') }}>Đặt lại mật khẩu</button>
            {u.hasTotp && u.id !== me.id && <button disabled={busy} onClick={async () => { if (await askConfirm(`Gỡ mã xác thực của ${u.userName}?`, 'Dùng khi người này mất điện thoại và mất mã dự phòng. Các phiên đang mở sẽ đóng.', 'Gỡ mã', true)) act(() => post(`/admin/users/${u.id}/totp-reset`), 'Đã gỡ mã xác thực và đóng các phiên.') }}>Đặt lại mã xác thực</button>}
          </td></tr>)}</tbody></table></div>

      {viewed && [...new Map(viewed.grants.map(g => [g.companyId, g.companyCode]))].map(([cid, ccode]) => <div key={cid}>
        <h4>Quyền thực tế của {viewed.userName} tại {ccode}</h4>
        <table className="grid" aria-label={`Quyền thực tế tại ${ccode}`}><thead><tr><th>Phân hệ</th><th>Thao tác</th><th>Vai trò cấp</th></tr></thead>
          <tbody>{effectivePermissions(viewed.grants, cid, roles, catalog).flatMap(m => m.permissions.map((x, i) => <tr key={x.code}><td>{i === 0 ? m.label : ''}</td><td>{x.label}</td><td>{x.from.join(', ')}</td></tr>))}</tbody></table>
        {(() => { const note = roleSetupNote(codesAt(viewed.grants, cid)); return note && <p className="msg error" role="status">{note}</p> })()}
      </div>)}

      <h4>Thêm người dùng</h4>
      <div className="form-row">
        <label>Tên đăng nhập <input value={form.userName} onChange={e => setForm(f => ({ ...f, userName: e.target.value }))} /></label>
        <label>Họ tên <input value={form.fullName} onChange={e => setForm(f => ({ ...f, fullName: e.target.value }))} /></label>
        <label>Mật khẩu ban đầu <input type="password" autoComplete="new-password" value={form.password} onChange={e => setForm(f => ({ ...f, password: e.target.value }))} /></label>
        <button disabled={busy || !form.userName || !form.password} onClick={createUser}>Tạo</button>
      </div>

      <h4>Cấp vai trò tại công ty</h4>
      <div className="form-row">
        <label>Người dùng <select value={grant.userId} onChange={e => setGrant(g => ({ ...g, userId: e.target.value }))}><option value="">—</option>{users.map(u => <option key={u.id} value={u.id}>{u.userName}</option>)}</select></label>
        <label>Công ty <select value={grant.companyId} onChange={e => setGrant(g => ({ ...g, companyId: e.target.value }))}><option value="">—</option>{companies.map(c => <option key={c.id} value={c.id}>{c.code} – {c.name}</option>)}</select></label>
        <label>Vai trò <select value={grant.roleCode} onChange={e => setGrant(g => ({ ...g, roleCode: e.target.value }))}><option value="">—</option>{roles.map(r => <option key={r.code} value={r.code}>{r.name}</option>)}</select></label>
        <button disabled={busy || !grant.userId || !grant.companyId || !grant.roleCode} onClick={() => act(() => post('/admin/grants', grant), 'Đã cấp vai trò.')}>Cấp</button>
      </div>
      {gains && <p className="muted">{gains.length ? `${target!.userName} sẽ có thêm: ${gains.join(', ')}.` : `${target!.userName} đã có đủ các quyền của vai trò này.`}</p>}
      {afterGrant && <p className="muted" role="status">Sau khi cấp: {afterGrant}</p>}
      <details><summary>Quyền của từng vai trò mặc định</summary>
        <table className="grid"><tbody>{roles.map(r => <tr key={r.code}><td>{r.name}</td><td style={{ whiteSpace: 'normal' }}>{r.permissions.join(', ')}</td></tr>)}</tbody></table>
      </details>
      <RolesEditor />
    </section>
  )
}

interface AutoStatus { provider: string; directory: string; hasPassphrase: boolean; lastWarning: string | null; enabled: boolean; reason: string; time: string; copyPath: string | null; keepDays: number; nextRunLocal: string | null; lastSuccessUtc: string | null; lastFile: string | null
  lastCopyOk: boolean | null; lastError: string | null; latestBackupUtc: string | null; latestFile: string | null; stale: boolean; staleReason: string | null; count: number
  lastFullCreatedUtc: string | null; lastFullVerifiedUtc: string | null; lastFullFile: string | null; lastCopyVerifiedUtc: string | null; lastDrillUtc: string | null; copyStale: boolean; copyWarning: string | null
  databaseKind: string; databaseWhere: string; attachmentsPath: string; attachmentsByConfiguration: boolean }
interface Storage { freeBytes: number | null; backups: number; backupBytes: number; temporaryItems: number; temporaryBytes: number; staleTemporaryItems: number; restoredItems: number; restoredBytes: number; warning: string | null }
interface PruneRow { fileName: string; delete: boolean; reason: string; createdAt: string | null; origin: string | null; full: boolean }
interface RestoreCheck { packageProvider: string | null; currentProvider: string; providerOk: boolean; toolsOk: boolean; masterKeyConfigured: boolean; freeBytes: number | null; neededBytes: number; spaceOk: boolean; problems: string[] }
const when = (utc: string | null | undefined) => utc ? new Date(utc).toLocaleString('vi-VN') : 'chưa có'
const mb = (n: number | null | undefined) => n == null ? 'không rõ' : `${formatMoney(String(Math.round(n / 1024 / 1024)))} MB`

/** Cấu hình sao lưu tự động của máy đang chạy ERP. Mật khẩu nhập hai lần: gõ nhầm một ký tự là mất mọi bản sao lưu về sau. */
function AutoBackupForm({ auto, busy, onSave, onRun }: { auto: AutoStatus; busy: boolean; onSave: (v: { enabled: boolean; time: string; keepDays: number; copyPath: string | null; passphrase: string | null }) => void; onRun: () => void }) {
  const [enabled, setEnabled] = useState(auto.enabled || !auto.hasPassphrase)
  const [time, setTime] = useState(auto.time.padStart(5, '0'))
  const [keep, setKeep] = useState(String(auto.keepDays))
  const [copy, setCopy] = useState(auto.copyPath ?? '')
  const [pass, setPass] = useState('')
  const [again, setAgain] = useState('')
  const problem = pass !== '' && pass.length < 12 ? 'Mật khẩu sao lưu cần ít nhất 12 ký tự.' : pass !== again ? 'Hai lần nhập mật khẩu chưa giống nhau.'
    : enabled && !auto.hasPassphrase && !pass ? 'Nhập mật khẩu sao lưu để bật.' : !/^\d+$/.test(keep) || Number(keep) < 1 ? 'Số ngày giữ phải từ 1 trở lên.' : ''
  return (
    <details open={!auto.enabled}><summary>Cài đặt sao lưu tự động</summary>
      <div className="form-row">
        <label><input type="checkbox" checked={enabled} onChange={e => setEnabled(e.target.checked)} /> Tự sao lưu mỗi ngày</label>
        <label>Giờ sao lưu <input type="time" value={time} onChange={e => setTime(e.target.value)} /></label>
        <label>Giữ bản tự động (ngày) <input type="number" min={1} max={3650} value={keep} onChange={e => setKeep(e.target.value)} /></label>
        <label>Chép thêm sang thư mục <input value={copy} onChange={e => setCopy(e.target.value)} placeholder="E:\SaoLuuHAK hoặc \\may-chu\sao-luu" /></label>
      </div>
      <div className="form-row">
        <label>{auto.hasPassphrase ? 'Đổi mật khẩu sao lưu tự động (trống = giữ nguyên)' : 'Mật khẩu sao lưu tự động (≥ 12 ký tự)'} <input type="password" autoComplete="new-password" value={pass} onChange={e => setPass(e.target.value)} /></label>
        <label>Nhập lại mật khẩu tự động <input type="password" autoComplete="new-password" value={again} onChange={e => setAgain(e.target.value)} /></label>
        <button className="primary" disabled={busy || problem !== ''} onClick={() => onSave({ enabled, time, keepDays: Number(keep), copyPath: copy.trim() || null, passphrase: pass || null })}>Lưu cài đặt</button>
        {auto.enabled && <button disabled={busy} onClick={onRun}>Chạy thử ngay</button>}
      </div>
      {problem && <p className="muted">{problem}</p>}
      <p className="muted">Ghi mật khẩu ra giấy và cất riêng: khôi phục cần đúng mật khẩu này <strong>và</strong> tệp <code>secret.key</code> trong thư mục dữ liệu. ERP không tự chép <code>secret.key</code>: chép một lần ra nơi an toàn khác máy này. Đổi mật khẩu thì các bản cũ vẫn mở bằng mật khẩu cũ. Thư mục chép thêm nên nằm ngoài máy này (ổ USB, ổ mạng) để còn dữ liệu khi hỏng máy. Bản theo lịch quá số ngày giữ sẽ tự xóa, nhưng luôn còn 7 bản lịch mới nhất, 7 bản đạt đủ mới nhất và bản đạt đủ gần nhất; bản làm tay, bản đã ghim và bản cũ không rõ nguồn không bao giờ tự xóa.
        {auto.provider === 'PostgreSQL' && ' Nhiều máy dùng chung dữ liệu thì chỉ bật trên một máy, nên là máy chủ.'}</p>
    </details>
  )
}

function Backups() {
  const [auto, setAuto] = useState<AutoStatus | null>(null)
  const [list, setList] = useState<BackupRow[]>([])
  const [pass, setPass] = useState('')
  const [note, setNote] = useState('')
  const [result, setResult] = useState<Verification | null>(null)
  const [issues, setIssues] = useState<{ total: number; items: BackupIssue[]; skip: number } | null>(null)
  const [pre, setPre] = useState<{ file: string; check: RestoreCheck } | null>(null)
  const [external, setExternal] = useState<BackupRow[] | null>(null)
  const [prune, setPrune] = useState<{ keepDays: number; primary: PruneRow[]; copy: PruneRow[] } | null>(null)
  const [storage, setStorage] = useState<Storage | null>(null)
  const [saved, setSaved] = useState(0)
  const [info, setInfo] = useState('')
  const { busy, error, run } = useAction()
  const load = useCallback(() => run(async () => { setList(await get<BackupRow[]>('/admin/backups')); setAuto(await get<AutoStatus>('/admin/backups/auto-status')) }), [run])
  useEffect(() => { load() }, [load])
  const showIssues = (file: string, skip: number) => run(async () => setIssues({ ...(await get<{ total: number; items: BackupIssue[] }>(`/admin/backups/issues?file=${encodeURIComponent(file)}&skip=${skip}&take=50`)), skip }))
  const check = async (fileName: string, restore: boolean) => {
    const p = await askText(`Mật khẩu của bản sao lưu ${fileName}`, '', { type: 'password' })
    if (p) run(async () => { setInfo(''); setIssues(null); setResult(await post<Verification>(`/admin/backups/${restore ? 'restore' : 'verify'}`, { fileName, passphrase: p })); await load() })
  }
  const rescue = async (fileName: string) => {
    const v = await askForm({ title: `Cứu riêng cơ sở dữ liệu từ ${fileName}`, note: 'Hồ sơ đính kèm của bản này chưa đủ. Cơ sở dữ liệu sẽ được giải ra vùng cách ly (rescue-…) kèm các tệp đã khớp, không dùng ngay làm dữ liệu chính. Lý do được ghi vào nhật ký.',
      fields: [{ key: 'reason', label: 'Lý do cứu', type: 'textarea' }, { key: 'pass', label: 'Mật khẩu của bản sao lưu', type: 'password' }], ok: 'Cứu riêng CSDL' })
    if (v?.reason.trim() && v.pass) run(async () => { setInfo(''); setResult(await post<Verification>('/admin/backups/restore', { fileName, passphrase: v.pass, rescueReason: v.reason })); await load() })
  }
  const pin = async (b: BackupRow) => {
    if (b.pinned) { if (await askConfirm(`Bỏ ghim ${b.fileName}?`, 'Bản theo lịch đã bỏ ghim có thể bị tự dọn khi quá số ngày giữ.')) run(async () => { await post('/admin/backups/pin', { fileName: b.fileName, pinned: false }); await load() }); return }
    const reason = await askText(`Lý do ghim ${b.fileName}`, '', { note: 'Bản đã ghim không bao giờ tự xóa, ví dụ bản trước khóa sổ năm hoặc trước nâng cấp.' })
    if (reason?.trim()) run(async () => { await post('/admin/backups/pin', { fileName: b.fileName, pinned: true, reason }); await load() })
  }
  const full = ageText(auto?.lastFullCreatedUtc)
  return (
    <section className="panel" data-section="backup">
      <h3>Sao lưu / khôi phục (mã hóa AES-256)</h3>
      <p className="muted">Bản sao lưu chứa toàn bộ dữ liệu mọi công ty, mã hóa bằng mật khẩu sao lưu — <strong>mất mật khẩu là mất bản sao lưu</strong>; lưu mật khẩu tách riêng. Khôi phục không ghi đè dữ liệu đang chạy: hệ thống giải mã, đối chiếu cơ sở dữ liệu và từng tệp đính kèm với sổ rồi tạo {auto?.provider === 'PostgreSQL' ? 'cơ sở dữ liệu' : 'file'} riêng để người vận hành chuyển sang.</p>
      {auto && (auto.enabled
        ? <div className={`msg ${auto.lastError ? 'error' : 'ok'}`}>Sao lưu tự động: <strong>bật</strong>, mỗi ngày lúc {auto.time}{auto.copyPath ? `, chép thêm sang ${auto.copyPath}` : ', CHƯA chép ra ngoài máy này'}.
            {auto.nextRunLocal && ` Lần tới: ${when(auto.nextRunLocal)}.`}
            {auto.lastError && ` Lỗi: ${auto.lastError}`}</div>
        : <div className="msg error">Sao lưu tự động: <strong>chưa bật</strong>. {auto.reason !== 'Chưa bật.' && auto.reason} Dữ liệu chỉ nằm trên máy này; đặt mật khẩu và bấm "Lưu cài đặt" bên dưới để bật.</div>)}
      {auto && <table className="grid" data-testid="backup-milestones"><tbody>
        <tr><td>Bản tạo gần nhất</td><td>{when(auto.latestBackupUtc)}{auto.latestFile ? ` (${auto.latestFile})` : ''}</td></tr>
        <tr><td>Bản kiểm tra đầy đủ gần nhất</td><td>{auto.lastFullCreatedUtc ? `tạo ${when(auto.lastFullCreatedUtc)} (${full}), kiểm tra ${when(auto.lastFullVerifiedUtc)}` : 'chưa có'}{auto.lastFullFile ? ` (${auto.lastFullFile})` : ''}</td></tr>
        <tr><td>Chép ra ngoài đã kiểm</td><td>{auto.copyPath ? when(auto.lastCopyVerifiedUtc) : 'chưa khai nơi chép'}</td></tr>
        <tr><td>Diễn tập phục hồi gần nhất</td><td>{when(auto.lastDrillUtc)}</td></tr>
        <tr><td>Nơi đang lưu dữ liệu</td><td>{auto.databaseKind}: <code>{auto.databaseWhere}</code>; ảnh, tệp đính kèm: <code>{auto.attachmentsPath}</code></td></tr>
      </tbody></table>}
      {auto?.stale && <div className="msg error">{auto.staleReason ?? 'Đã quá 48 giờ chưa có bản sao lưu đã kiểm tra đầy đủ.'} Bấm "Sao lưu ngay" rồi "Kiểm tra", hoặc bật sao lưu tự động.</div>}
      {auto?.copyStale && <div className="msg error">Quá 48 giờ chưa chép được bản đã kiểm ra {auto.copyPath}.</div>}
      {auto?.copyWarning && <div className="msg error">{auto.copyWarning}</div>}
      {auto?.lastWarning && <div className="msg error">{auto.lastWarning}</div>}
      <ErrorBox error={error} />
      {info && !error && <div className="msg ok">{info}</div>}
      {auto && <AutoBackupForm key={JSON.stringify([auto.enabled, auto.time, auto.keepDays, auto.copyPath, auto.hasPassphrase, saved])} auto={auto} busy={busy}
        onSave={v => run(async () => { setInfo(''); await put('/admin/backups/auto-config', v); setSaved(n => n + 1); setInfo(v.enabled ? 'Đã bật sao lưu tự động.' : 'Đã lưu; sao lưu tự động đang tắt.'); await load() })}
        onRun={() => run(async () => {
          setInfo(''); await post('/admin/backups/auto-run')
          const now = await get<AutoStatus>('/admin/backups/auto-status')
          setAuto(now); setList(await get<BackupRow[]>('/admin/backups'))
          if (!now.lastError) setInfo(`Đã sao lưu và kiểm tra ${now.lastFile}${now.copyPath && now.lastCopyOk ? ', đã chép và đọc lại ở ' + now.copyPath : ''}.`)
        })} />}
      <h4>Sao lưu bằng tay</h4>
      <div className="form-row">
        <label>Mật khẩu sao lưu (≥ 12 ký tự) <input type="password" autoComplete="new-password" value={pass} onChange={e => setPass(e.target.value)} /></label>
        <label>Ghi chú <input value={note} onChange={e => setNote(e.target.value)} placeholder="Trước khi khóa sổ tháng…" /></label>
        <button className="primary" disabled={busy || pass.length < 12} onClick={() => run(async () => {
          const b = await post<BackupRow>('/admin/backups', { passphrase: pass, note }); setPass('')
          setInfo(`Đã sao lưu ${b.fileName}${b.attachmentStatus === 'Incomplete' ? ', nhưng lúc tạo đã thiếu hoặc sai tệp đính kèm' : ''}. Bấm "Kiểm tra" để có bản đạt đủ.`); await load()
        })}>Sao lưu ngay</button>
      </div>
      <div className="scroll"><table className="grid"><thead><tr><th>File</th><th>Tạo lúc</th><th>Nguồn</th><th>Tình trạng</th><th>Kiểm tra lúc</th><th>Chép ngoài</th><th className="num">Dung lượng</th><th>Ghi chú</th><th /></tr></thead>
        <tbody>{list.map(b => { const st = rowState(b); return <tr key={b.fileName}><td>{b.fileName}{b.pinned ? ' (ghim)' : ''}</td><td>{when(b.createdAt)}</td><td>{originLabel(b.origin)}</td>
          <td style={{ color: `var(--${st.tone === 'error' ? 'danger' : st.tone})` }}>{st.text}</td><td>{b.lastVerify ? when(b.lastVerify.atUtc) : ''}</td><td>{b.lastCopyUtc ? when(b.lastCopyUtc) : ''}</td>
          <td className="num">{formatMoney(String(b.size))}</td><td>{b.note}</td>
          <td style={{ display: 'flex', gap: 6 }}><button disabled={busy} onClick={() => check(b.fileName, false)}>Kiểm tra</button>
            <button disabled={busy} onClick={() => run(async () => setPre({ file: b.fileName, check: await get<RestoreCheck>(`/admin/backups/restore-check?file=${encodeURIComponent(b.fileName)}`) }))}>Chuẩn bị phục hồi</button>
            <button disabled={busy} onClick={() => pin(b)}>{b.pinned ? 'Bỏ ghim' : 'Ghim'}</button></td></tr> })}</tbody></table></div>
      {pre && <div className={`msg ${pre.check.problems.length === 0 ? 'ok' : 'error'}`} data-testid="restore-check">
        <strong>Chuẩn bị phục hồi {pre.file}</strong>: gói {pre.check.packageProvider ?? 'không ghi chế độ'}, phần mềm đang chạy {pre.check.currentProvider}; công cụ {pre.check.toolsOk ? 'sẵn sàng' : 'chưa sẵn sàng'};
        khóa chủ {pre.check.masterKeyConfigured ? 'có' : 'CHƯA CÓ'}; chỗ trống {mb(pre.check.freeBytes)} / cần khoảng {mb(pre.check.neededBytes)}.
        {pre.check.problems.length > 0 && <ul>{pre.check.problems.map(p => <li key={p}>{p}</li>)}</ul>}
        <div className="form-row"><button disabled={busy || !pre.check.providerOk || !pre.check.spaceOk} onClick={() => check(pre.file, true)}>Kiểm tra rồi phục hồi ra {auto?.provider === 'PostgreSQL' ? 'cơ sở dữ liệu' : 'file'} riêng</button>
          <button disabled={busy} onClick={() => rescue(pre.file)}>Chỉ cứu riêng CSDL…</button><button onClick={() => setPre(null)}>Đóng</button></div>
        <p className="muted">Bước này không ghi gì: chỉ đọc phần đầu gói và kiểm tra máy. Phục hồi luôn giải ra vùng riêng; chuyển sang dùng bản phục hồi làm theo hướng dẫn vận hành, sau khi đã đối chiếu số liệu.</p>
      </div>}
      {result && <div className={`msg ${result.recoveryReady ? 'ok' : 'error'}`} data-testid="backup-result">
        {result.fileName}: cơ sở dữ liệu <strong>{result.databaseValid ? 'đạt' : 'KHÔNG ĐẠT'}</strong> (toàn vẹn {result.integrity}, chuỗi nhật ký hệ thống {result.systemAuditChainOk ? 'nguyên vẹn' : 'BỊ HỎNG'});
        hồ sơ đính kèm <strong>{result.attachmentStatus === 'Complete' ? 'đủ và đúng' : result.attachmentStatus === 'None' ? 'không có tệp' : 'CHƯA ĐỦ'}</strong>;
        {result.recoveryReady ? ' sẵn sàng phục hồi.' : restoreChoice(result) === 'rescue' ? ' chỉ cứu riêng được cơ sở dữ liệu.' : ' không phục hồi được.'}
        <ul>{result.companies.map(c => <li key={c.companyCode}>{c.companyCode}: {c.vouchers} chứng từ, {c.journalEntries} bút toán, chuỗi nhật ký {c.brokenAuditSeq == null ? 'nguyên vẹn' : `hỏng từ #${c.brokenAuditSeq}`}; tệp đính kèm {c.attachmentsOk}/{c.attachmentsExpected} khớp{c.attachmentsWithProblems > 0 ? `, ${c.attachmentsWithProblems} có vấn đề` : ''}</li>)}</ul>
        {result.issueCount > 0 && <div>{result.issueCount} nguyên nhân: <ul>{result.issues.slice(0, 5).map((i, n) => <li key={n}>{issueLabel(i.kind)}{i.company ? ` (${i.company})` : ''}: {i.message}</li>)}</ul>
          <button disabled={busy} onClick={() => showIssues(result.fileName, 0)}>Xem đủ danh sách</button></div>}
        {result.restoredPath && <div>{result.rescueOnly ? 'Đã cứu riêng cơ sở dữ liệu ra' : 'Đã khôi phục ra'} <code>{result.restoredPath}</code>.{result.rescueOnly ? ' Đây là bản cứu trong vùng cách ly, không đưa vào sử dụng khi chưa đối chiếu và bổ sung hồ sơ.' : ' Dừng phần mềm, đặt Hak:DatabasePath trỏ tới file này rồi khởi động lại, sau khi đã đối chiếu số liệu theo hướng dẫn vận hành.'}</div>}
        {result.restoredDatabase && <div>{result.rescueOnly ? 'Đã cứu riêng ra cơ sở dữ liệu' : 'Đã khôi phục ra cơ sở dữ liệu'} <code>{result.restoredDatabase}</code>. Muốn dùng bản này: mọi người thoát phần mềm, rồi ở mỗi máy vào Nơi lưu dữ liệu, bấm Đổi mật khẩu, thông tin kết nối và nhập tên này. Máy khai bằng biến môi trường thì đổi <code>Database=</code> trong <code>ConnectionStrings__Hak</code>.</div>}
        {result.restoredAttachmentsPath && <div>Ảnh, tệp đính kèm đã khớp sổ ở <code>{result.restoredAttachmentsPath}</code>. Khi chuyển sang bản phục hồi, thư mục ảnh đang dùng là <code>{auto?.attachmentsPath}</code>{auto?.attachmentsByConfiguration ? ' (khai bằng Hak:AttachmentsPath)' : ''}: dùng thư mục phục hồi thay cho nó, không chép trộn vào thư mục cũ.</div>}
        {result.restoreState === 'partial' && <div><strong>Phục hồi dở:</strong> {result.restoreProblem}
          <div className="form-row"><button disabled={busy} onClick={() => run(async () => { await post('/admin/backups/restore-resume', { fileName: result.fileName }); setResult({ ...result, restoreState: 'complete', restoreProblem: null }); setInfo('Đã chuyển xong ảnh, tệp đính kèm.'); await load() })}>Tiếp tục</button>
            <button disabled={busy} onClick={async () => { if (await askConfirm('Quay lui lần phục hồi này?', 'Xóa đúng các tệp, thư mục do lần phục hồi này tạo. Dữ liệu đang chạy và bản sao lưu không bị đụng.', 'Quay lui', true)) run(async () => { await post('/admin/backups/restore-rollback', { fileName: result.fileName }); setResult(null); setInfo('Đã quay lui lần phục hồi.'); await load() }) }}>Quay lui</button></div></div>}
        {result.missingAttachments > 0 && <div>{result.missingAttachments} tệp đính kèm có trong sổ nhưng không có trong bản sao lưu.</div>}
        {!result.recoveryReady && restoreChoice(result) === 'rescue' && !result.restoredPath && !result.restoredDatabase && <button disabled={busy} onClick={() => rescue(result.fileName)}>Chỉ cứu riêng CSDL…</button>}
      </div>}
      {issues && <div className="msg" data-testid="backup-issues"><ul>{issues.items.map((i, n) => <li key={n}>{issueLabel(i.kind)}{i.company ? ` (${i.company})` : ''}{i.path ? ` ${i.path}` : ''}: {i.message}</li>)}</ul>
        <div className="form-row"><span className="muted">{issues.skip + 1}–{Math.min(issues.skip + 50, issues.total)} / {issues.total}</span>
          <button disabled={busy || issues.skip === 0} onClick={() => result && showIssues(result.fileName, Math.max(0, issues.skip - 50))}>Trước</button>
          <button disabled={busy || issues.skip + 50 >= issues.total} onClick={() => result && showIssues(result.fileName, issues.skip + 50)}>Sau</button>
          <button onClick={() => setIssues(null)}>Đóng</button></div></div>}
      <details><summary>Lấy gói từ bản chép ngoài</summary>
        <p className="muted">Khi máy này mất dữ liệu mà còn bản ở nơi chép ngoài: chọn một bản để lấy về thư mục sao lưu (không ghi đè), rồi bấm Kiểm tra và Chuẩn bị phục hồi.</p>
        <button disabled={busy || !auto?.copyPath} onClick={() => run(async () => setExternal(await get<BackupRow[]>('/admin/backups/external')))}>Xem bản ở {auto?.copyPath ?? 'nơi chép (chưa khai)'}</button>
        {external && <table className="grid"><tbody>{external.map(b => <tr key={b.fileName}><td>{b.fileName}</td><td>{when(b.createdAt)}</td><td>{originLabel(b.origin)}</td>
          <td><button disabled={busy || list.some(x => x.fileName === b.fileName)} onClick={() => run(async () => { await post('/admin/backups/import', { fileName: b.fileName }); setInfo(`Đã lấy ${b.fileName} về thư mục sao lưu.`); await load() })}>{list.some(x => x.fileName === b.fileName) ? 'Đã có' : 'Lấy về'}</button></td></tr>)}</tbody></table>}
      </details>
      <details><summary>Dọn bản cũ và dung lượng</summary>
        <div className="form-row"><button disabled={busy} onClick={() => run(async () => setPrune(await get<{ keepDays: number; primary: PruneRow[]; copy: PruneRow[] }>('/admin/backups/prune-preview')))}>Xem trước danh sách dọn</button>
          <button disabled={busy} onClick={() => run(async () => setStorage(await get<Storage>('/admin/backups/storage')))}>Kiểm kê thư mục sao lưu</button></div>
        {prune && <table className="grid"><thead><tr><th>Nơi</th><th>File</th><th>Nguồn</th><th>Việc</th><th>Lý do</th></tr></thead>
          <tbody>{[...prune.primary.map(p => ['Thư mục chính', p] as const), ...prune.copy.map(p => ['Nơi chép', p] as const)].map(([where, p]) => <tr key={where + p.fileName}><td>{where}</td><td>{p.fileName}</td><td>{originLabel(p.origin)}</td>
            <td style={p.delete ? { color: 'var(--danger)' } : undefined}>{p.delete ? 'Sẽ xóa' : 'Giữ'}</td><td style={{ whiteSpace: 'normal' }}>{p.reason}</td></tr>)}</tbody></table>}
        {storage && <div className={`msg ${storage.warning ? 'error' : 'ok'}`}>{storage.backups} bản ({mb(storage.backupBytes)}), vùng tạm {storage.temporaryItems} mục ({mb(storage.temporaryBytes)}, {storage.staleTemporaryItems} của tác vụ đã dừng),
          {' '}{storage.restoredItems} bản phục hồi đã giải ra ({mb(storage.restoredBytes)}, không tự dọn), ổ còn trống {mb(storage.freeBytes)}.{storage.warning ? ` ${storage.warning}` : ''}</div>}
      </details>
    </section>
  )
}

function AuditLog() {
  const [rows, setRows] = useState<AuditRow[] | null>(null)
  const [total, setTotal] = useState(0)
  const [fs, patchFs, clearFs] = useFilterState('audit')
  const filter = { from: fs.from, to: fs.to, action: fs.q.trim() }
  const [skip, setSkip] = useState(0)
  const [chain, setChain] = useState('')
  const { busy, error, run } = useAction()
  const take = 50
  const load = useCallback((s: number) => run(async () => {
    const q = new URLSearchParams({ skip: String(s), take: String(take) })
    if (filter.from) q.set('from', filter.from)
    if (filter.to) q.set('to', filter.to)
    if (filter.action) q.set('action', filter.action)
    const page = await get<{ total: number; rows: AuditRow[] }>(`/audit?${q}`)
    setRows(page.rows); setTotal(page.total); setSkip(s)
  }), [run, filter.from, filter.to, filter.action])
  const [visible, setVisible] = useState(false)
  useEffect(() => { get('/audit?take=1').then(() => setVisible(true)).catch(() => setRows(null)) }, [])   // hidden without audit.view
  useEffect(() => { if (!visible) return; const t = setTimeout(() => { load(0) }, 350); return () => clearTimeout(t) }, [visible, load])
  if (rows === null) return null
  return (
    <section className="panel" data-section="audit">
      <h3>Nhật ký kiểm toán (công ty đang chọn)</h3>
      <ErrorBox error={error} />
      <SmartFilter label="Nhật ký kiểm toán" state={fs} patch={patchFs} clear={clearFs} dateLabel="thời điểm ghi" shown={rows.length} total={total}
        placeholder="Hành động bắt đầu bằng: voucher.post, loan., …" hint="Gõ phần đầu của tên hành động (ví dụ voucher.post, asset.). Máy chủ lọc theo khoảng ngày và tiền tố này." />
      <div className="form-row">
        <button disabled={busy} onClick={() => run(async () => {
          const r = await get<{ intact: boolean; firstBrokenSeq: number | null }>('/audit/verify')
          setChain(r.intact ? 'Chuỗi băm nhật ký nguyên vẹn.' : `Chuỗi băm BỊ HỎNG từ bản ghi #${r.firstBrokenSeq} — dữ liệu nhật ký đã bị sửa ngoài phần mềm.`)
        })}>Kiểm tra chuỗi băm</button>
      </div>
      {chain && <div className={`msg ${chain.startsWith('Chuỗi băm nhật ký nguyên') ? 'ok' : 'error'}`}>{chain}</div>}
      <div className="scroll"><table className="grid"><thead><tr><th>#</th><th>Thời điểm</th><th>Người dùng</th><th>Máy</th><th>Hành động</th><th>Đối tượng</th><th>Kết quả</th><th>Dữ liệu</th></tr></thead>
        <tbody>{rows.map(r => <tr key={r.seq}><td>{r.seq}</td><td>{new Date(r.at).toLocaleString('vi-VN')}</td><td>{r.userName}</td><td>{r.device}</td><td>{r.action}</td>
          <td>{r.entityType}{r.entityId ? ` ${r.entityId.slice(0, 8)}` : ''}</td><td>{r.result}</td>
          <td title={readable(r.dataJson)} style={{ maxWidth: 360, overflow: 'hidden', textOverflow: 'ellipsis' }}>{readable(r.dataJson)}</td></tr>)}</tbody></table></div>
      <div className="form-row" style={{ marginTop: 6 }}>
        <span className="muted">{skip + 1}–{Math.min(skip + take, total)} / {total}</span>
        <button disabled={busy || skip === 0} onClick={() => load(Math.max(0, skip - take))}>Trước</button>
        <button disabled={busy || skip + take >= total} onClick={() => load(skip + take)}>Sau</button>
      </div>
    </section>
  )
}
