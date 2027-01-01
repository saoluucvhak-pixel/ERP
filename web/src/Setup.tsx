import { setDistinctApprover } from './approval'
import { useCallback, useEffect, useState } from 'react'
import { get, post, put, type Account } from './api'
import { AccountSelect, ErrorBox } from './common'
import { navStore } from './nav'
import { SETUP_CATALOGS, SETUP_MENU, isSetupTab } from './setupsteps'
import { hasPermission, usePermission } from './perms'
import { canOpenScreen } from './screenaccess'
import { useAction } from './hooks'
import { AutoPosting } from './AutoPosting'
import { roleHints } from './rolehints'
import { RegimeChangeView } from './RegimeChange'
import { NumberingView } from './Numbering'
import { PrintTemplates } from './PrintTemplates'
import { SetupStart } from './SetupStart'
import { confirmLeave } from './unsaved'
import { forgetFilterContext } from './filtercontext'

/** Thiết lập công ty: cách phần mềm hạch toán, duyệt, đánh số và in. Danh mục (tài khoản, kho, vật tư, ngân hàng) là các màn riêng ở phân hệ Danh mục. */
export function SetupView() {
  const [tab, show] = useState(() => { const t = navStore.intent?.setupTab; return isSetupTab(t) ? t : 'start' })
  const setTab = async (k: string) => { if (k in SETUP_CATALOGS) { await navStore.go?.(SETUP_CATALOGS[k]); return } if (isSetupTab(k) && k !== tab && await confirmLeave()) show(k) }
  return (
    <>
      <div className="toolbar"><h2>Thiết lập</h2></div>
      <div className="setup">
      <nav className="side-nav" aria-label="Mục thiết lập">{SETUP_MENU.map(g => <section key={g.title} aria-label={g.title}><h3>{g.title}</h3>
        {g.items.filter(i => !i.screen || canOpenScreen(i.screen, hasPermission)).map(i => <button key={i.label} className={i.tab === tab ? 'active' : ''} aria-current={i.tab === tab ? 'page' : undefined}
          title={i.screen ? 'Mở màn riêng' : undefined} onClick={() => (i.screen ? navStore.go?.(i.screen) : setTab(i.tab!))}>{i.label}{i.screen && <span className="muted" aria-hidden> ↗</span>}</button>)}</section>)}</nav>
      <div>
      {tab === 'start' && <SetupStart go={setTab} />}
      {tab === 'roles' && <Roles />}
      {tab === 'years' && <Years />}
      {tab === 'regime' && <RegimeChangeView />}
      {tab === 'numbering' && <NumberingView />}
      {tab === 'print' && <PrintTemplates />}
      {tab === 'auto' && <AutoPosting go={setTab} />}
      {tab === 'approval' && <ApprovalPolicy />}
      {tab === 'vat' && <VatFrequency />}
      </div></div>
    </>
  )
}

/** Kỳ kê khai thuế GTGT của công ty: cùng một thiết lập với tab Khấu trừ của màn Thuế GTGT và bảng kiểm khóa sổ. */
function VatFrequency() {
  const [quarterly, setQuarterly] = useState<boolean | null>()
  const [info, setInfo] = useState('')
  const allowed = usePermission('config.manage')
  const { busy, error, run } = useAction()
  useEffect(() => { run(async () => setQuarterly((await get<{ quarterly: boolean | null }>('/settings/vat-frequency')).quarterly)) }, [run])
  const save = (v: string) => run(async () => { await put('/settings/vat-frequency', { quarterly: v === 'quarter' }); setQuarterly(v === 'quarter'); setInfo('Đã lưu kỳ kê khai của công ty.') })
  return (
    <section className="panel">
      <h3>Kỳ kê khai thuế GTGT</h3>
      <ErrorBox error={error} />
      {info && !error && <div className="msg ok" role="status">{info}</div>}
      {quarterly !== undefined && <div className="form-row"><label>Kỳ kê khai <select aria-label="Kỳ kê khai thuế GTGT của công ty" disabled={busy || !allowed} value={quarterly === null ? '' : quarterly ? 'quarter' : 'month'} onChange={e => save(e.target.value)}>
        {quarterly === null && <option value="">chọn kỳ</option>}<option value="month">Theo tháng</option><option value="quarter">Theo quý</option></select></label></div>}
      {!allowed && <p className="muted">Đổi kỳ kê khai cần quyền thiết lập (config.manage).</p>}
      <p className="muted">Màn Thuế GTGT (khấu trừ cuối kỳ) và bảng kiểm khóa sổ dùng kỳ này.</p>
    </section>
  )
}

interface RoleRow { code: string; module: string; description: string; optional: boolean; account: string | null }

function Roles() {
  const [roles, setRoles] = useState<RoleRow[]>([])
  const [accounts, setAccounts] = useState<Account[]>([])
  const [pick, setPick] = useState<Record<string, string>>({})
  const [info, setInfo] = useState('')
  const { busy, error, run } = useAction()
  const load = useCallback(() => run(async () => { setRoles(await get<RoleRow[]>('/rules/account-roles')); setAccounts(await get<Account[]>('/accounts')) }), [run])
  useEffect(() => { load() }, [load])
  const missing = roles.filter(r => !r.account && !r.optional).length
  const chosen = Object.entries(pick).filter(([, id]) => id)
  const suggest = () => {
    const found = roleHints(roles.filter(r => !r.account && !pick[r.code]).map(r => r.code), accounts), n = Object.keys(found).length
    setPick(p => ({ ...found, ...p })); setInfo(n ? `Đã điền gợi ý cho ${n} vai trò, chưa lưu. Xem lại từng tài khoản rồi bấm Lưu.` : 'Không có gợi ý nào chắc chắn. Chọn tay từng vai trò.')
  }
  const saveAll = () => run(async () => {
    try { for (const [roleCode, id] of chosen) { await post('/rules/role-mappings', { roleCode, accountCode: accounts.find(a => a.id === id)?.code }); setPick(p => { const n = { ...p }; delete n[roleCode]; return n }) } }
    finally { setRoles(await get<RoleRow[]>('/rules/account-roles')) }
    setInfo(`Đã lưu ${chosen.length} vai trò.`)
  })
  return (
    <>
      <p className="muted">Các phân hệ hạch toán qua <strong>vai trò</strong>, không gán cứng số hiệu tài khoản. Kế toán trưởng ánh xạ mỗi vai trò tới một TK chi tiết của công ty theo chế độ kế toán áp dụng. Thiếu ánh xạ thì phân hệ đó từ chối ghi sổ (RULE_ROLE_UNMAPPED).</p>
      <ErrorBox error={error} />
      {info && !error && <div className="msg ok">{info}</div>}
      {missing > 0 && <div className="msg error">{missing} vai trò bắt buộc chưa ánh xạ — chỉ cần ánh xạ vai trò của các phân hệ công ty sử dụng.</div>}
      <div className="toolbar"><button disabled={busy || roles.length === 0} onClick={suggest}>Gợi ý theo số hiệu tài khoản</button>
        {chosen.length > 0 && <button className="primary" disabled={busy} onClick={saveAll}>Lưu {chosen.length} vai trò đã chọn</button>}</div>
      <div className="scroll"><table className="grid"><thead><tr><th>Phân hệ</th><th>Vai trò</th><th>Ý nghĩa</th><th>Đang ánh xạ</th><th>Đổi thành</th><th /></tr></thead>
        <tbody>{roles.map(r => <tr key={r.code}><td>{r.module}</td><td>{r.code}</td><td style={{ whiteSpace: 'normal', minWidth: 260 }}>{r.description}</td>
          <td>{r.account ?? <span className="muted">{r.optional ? 'tùy chọn (dùng vai trò chung)' : 'chưa ánh xạ'}</span>}</td>
          <td><AccountSelect accounts={accounts} value={pick[r.code] ?? ''} onChange={v => setPick(p => ({ ...p, [r.code]: v }))} ariaLabel={`TK cho ${r.code}`} /></td>
          <td>{pick[r.code] && <button disabled={busy} onClick={() => run(async () => {
            const code = accounts.find(a => a.id === pick[r.code])?.code
            await post('/rules/role-mappings', { roleCode: r.code, accountCode: code }); setInfo(`Đã ánh xạ ${r.code} → ${code}.`)
            setPick(p => { const n = { ...p }; delete n[r.code]; return n }); await load()
          })}>Lưu</button>}</td></tr>)}</tbody></table></div>
    </>
  )
}

function Years() {
  const [y, setY] = useState({ code: '', startDate: '', endDate: '' })
  const [info, setInfo] = useState('')
  const { busy, error, run } = useAction()
  // Mở năm cần quyền thiết lập hệ thống ở máy chủ: thiếu quyền thì khóa cả biểu mẫu và nói rõ trước khi điền, không để điền xong mới bị từ chối (rà soát đợt 23).
  const allowed = usePermission('config.manage')
  return (
    <section className="panel">
      <h3>Mở năm tài chính mới</h3>
      <p className="muted">Kỳ kế toán theo tháng được tạo tự động; khóa / mở kỳ ở màn hình Kỳ kế toán.</p>
      <ErrorBox error={error} />
      {info && !error && <div className="msg ok">{info}</div>}
      {!allowed && <p className="muted" role="status">Mở năm tài chính cần quyền thiết lập hệ thống (config.manage), thường thuộc vai trò quản trị công ty (ADMIN). Nhờ người có quyền này mở năm; các ô bên dưới đang khóa.</p>}
      <fieldset disabled={!allowed} style={{ border: 0, padding: 0, margin: 0 }}><div className="form-row">
        <label>Mã năm <input value={y.code} onChange={e => setY(x => ({ ...x, code: e.target.value }))} placeholder="2027" /></label>
        <label>Từ ngày <input type="date" value={y.startDate} onChange={e => setY(x => ({ ...x, startDate: e.target.value }))} /></label>
        <label>Đến ngày <input type="date" value={y.endDate} onChange={e => setY(x => ({ ...x, endDate: e.target.value }))} /></label>
        <button disabled={busy || !y.code || !y.startDate || !y.endDate} onClick={() => run(async () => { await post('/fiscal-years', y); forgetFilterContext(); setInfo(`Đã mở năm tài chính ${y.code}.`); setY({ code: '', startDate: '', endDate: '' }) })}>Mở năm</button>
      </div></fieldset>
    </section>
  )
}

/** Một người được lập và duyệt, hay bắt buộc hai người khác nhau. Áp dụng cho mọi bước duyệt của công ty. */
function ApprovalPolicy() {
  const [distinct, setDistinct] = useState<boolean | null>(null)
  const [info, setInfo] = useState('')
  const { busy, error, run } = useAction()
  const load = useCallback(() => run(async () => setDistinct((await get<{ requireDistinctApprover: boolean }>('/settings/approval')).requireDistinctApprover)), [run])
  useEffect(() => { load() }, [load])
  const choose = (v: boolean) => run(async () => { await put('/settings/approval', { requireDistinctApprover: v }); setDistinct(v); setDistinctApprover(v); setInfo('Đã lưu. Áp dụng ngay cho các thao tác duyệt tiếp theo.') })
  return (
    <section className="panel">
      <h3>Quy trình lập và duyệt</h3>
      <p className="muted">Chọn cách làm của công ty. Cả hai cách đều được ghi nhật ký kiểm toán và chỉ người có quyền Thiết lập hệ thống mới đổi được.</p>
      <ErrorBox error={error} />
      {info && !error && <div className="msg ok">{info}</div>}
      {distinct !== null && (
        <div className="form-row" style={{ flexDirection: 'column' }}>
          <label className="check"><input type="radio" name="approval" disabled={busy} checked={!distinct} onChange={() => choose(false)} />
            <span><b>Một người lập và duyệt được</b> — phù hợp doanh nghiệp nhỏ, ít nhân sự.</span></label>
          <label className="check"><input type="radio" name="approval" disabled={busy} checked={distinct} onChange={() => choose(true)} />
            <span><b>Lập và duyệt do hai người khác nhau</b> — kiểm soát chéo, áp dụng cho chứng từ, hóa đơn, phiếu kho, thẻ tài sản, khế ước vay, đơn hàng, lệnh chi và xác minh mẫu báo cáo.</span></label>
        </div>
      )}
    </section>
  )
}
