import { useCallback, useEffect, useState } from 'react'
import { get, type Voucher } from './api'
import { ErrorBox } from './common'
import { useFilterState } from './filterstate'
import { useFresh } from './fresh'
import { useAction, useCatalog } from './hooks'
import { usePermission } from './perms'
import { STATUS_VI, TYPE_VI } from './labels'
import { afterParams, appendPage, pageState, type ListPage } from './listpages.ts'
import { formatDate, formatMoney } from './money'
import { navStore } from './nav'
import { SmartFilter } from './SmartFilter'

export function LinesTable({ voucher }: { voucher: Voucher }) {
  const { accounts, partners } = useCatalog()
  const acc = (id: string) => accounts.find(a => a.id === id)?.code ?? id.slice(0, 8)
  const par = (id: string | null) => (id ? partners.find(p => p.id === id)?.code ?? '' : '')
  return (
    <div className="scroll"><table className="grid">
      <thead><tr><th>#</th><th>Tài khoản</th><th>Đối tượng</th><th>Diễn giải</th><th className="num">Nợ</th><th className="num">Có</th></tr></thead>
      <tbody>
        {voucher.lines.map(l => (
          <tr key={l.lineNo}><td>{l.lineNo}</td><td>{acc(l.accountId)}</td><td>{par(l.partnerId)}</td><td>{l.description}</td>
            <td className="num">{l.side === 'D' ? formatMoney(l.amount) : ''}</td><td className="num">{l.side === 'C' ? formatMoney(l.amount) : ''}</td></tr>
        ))}
      </tbody>
      <tfoot><tr><td colSpan={4}>Cộng</td><td className="num">{formatMoney(voucher.totalDebit)}</td><td className="num">{formatMoney(voucher.totalCredit)}</td></tr></tfoot>
    </table></div>
  )
}

const PAGE = 50
type Page = ListPage<Voucher>

/**
 * Bảng chứng từ đã lập đặt ngay dưới form nhập liệu: mới nhất trước, lọc và tìm ở máy chủ. Bấm một dòng thì xem định khoản tại chỗ nên không mất phần đang nhập;
 * sửa, duyệt, ghi sổ, in vẫn làm ở màn Chứng từ. `reload` đổi sau mỗi lần lập chứng từ để bảng có ngay chứng từ mới.
 */
export function PastVouchers({ id, title, types, madeBy, accountId, reload }: { id: string; title: string; types?: string[]; madeBy?: string; accountId?: string; reload?: unknown }) {
  const allowed = usePermission('voucher.view')
  const [f, patch, clear] = useFilterState(`past-${id}`)
  const [search, setSearch] = useState(f.q.trim())
  useEffect(() => { const t = setTimeout(() => setSearch(f.q.trim()), 350); return () => clearTimeout(t) }, [f.q])
  const type = f.sel.type || (types ?? []).join(','), status = f.sel.status ?? ''
  const query = new URLSearchParams({ newest: 'true', take: String(PAGE), ...(type ? { type } : {}), ...(madeBy ? { madeBy } : {}), ...(accountId ? { accountId } : {}), ...(status ? { status } : {}),
    ...(search ? { text: search } : {}), ...(f.from ? { from: f.from } : {}), ...(f.to ? { to: f.to } : {}) }).toString()
  const { value, load } = useFresh<Page>(query)
  const { busy, error, run } = useAction()
  const [openId, setOpenId] = useState('')
  const refresh = useCallback(() => run(() => load(() => get<Page>(`/vouchers?${query}`))), [run, load, query])
  useEffect(() => { if (allowed) refresh() }, [allowed, refresh, reload])
  if (!allowed) return null
  const list = value?.items ?? [], total = value?.total ?? 0, state = pageState(value)
  const more = () => run(() => load(async () => appendPage(value ?? { items: [], total: 0 }, await get<Page>(`/vouchers?${query}&${new URLSearchParams(afterParams(value?.next ?? undefined, list.length))}`))))
  return (
    <section className="panel" aria-label={title}>
      <h3>{title}</h3>
      <SmartFilter label={title} state={f} patch={patch} clear={clear} fields={['tk', 'kh', 'so']} dateLabel="ngày hạch toán" placeholder="Tìm số chứng từ, diễn giải; ví dụ >500tr" hint="Tìm theo số chứng từ hoặc diễn giải; >500tr, <=2ty để lọc theo số tiền (tổng bên Nợ)." shown={list.length} total={total}
        selects={[...(types && types.length > 1 ? [{ key: 'type', label: 'Loại', options: types.map(t => ({ value: t, label: TYPE_VI[t] ?? t })) }] : []),
          { key: 'status', label: 'Trạng thái', options: Object.entries(STATUS_VI).map(([k, label]) => ({ value: k, label })) }]} />
      <ErrorBox error={error} retry={refresh} />
      <div className="scroll"><table className="grid">
        <thead><tr><th>Ngày HT</th><th>Số</th><th>Loại</th><th>Diễn giải</th><th className="num">Số tiền</th><th>Trạng thái</th></tr></thead>
        <tbody>{list.map(v => <PastRow key={v.id} v={v} open={v.id === openId} toggle={() => setOpenId(x => (x === v.id ? '' : v.id))} />)}
          {value && list.length === 0 && <tr><td colSpan={6} className="muted">Không có chứng từ trong khoảng ngày đã chọn. Đổi khoảng ngày để xem chứng từ cũ hơn.</td></tr>}
          {state.hasMore && <tr><td colSpan={6} className="muted">Đang hiển thị {list.length}/{total}, mới nhất trước. <button disabled={busy} onClick={more}>Tải thêm</button></td></tr>}
          {state.changed && <tr><td colSpan={6} className="muted">Danh sách vừa thay đổi trong lúc tải (đang hiển thị {list.length}, nay có {total} chứng từ khớp bộ lọc). <button disabled={busy} onClick={refresh}>Tải lại</button></td></tr>}</tbody>
      </table></div>
    </section>
  )
}

function PastRow({ v, open, toggle }: { v: Voucher; open: boolean; toggle: () => void }) {
  return (
    <>
      <tr className={open ? 'selected' : ''} style={{ cursor: 'pointer' }} onClick={toggle}>
        <td>{formatDate(v.postingDate)}</td><td><button type="button" className="link" aria-expanded={open} onClick={e => { e.stopPropagation(); toggle() }}>{v.number}</button></td><td>{TYPE_VI[v.voucherType] ?? v.voucherType}</td><td>{v.description}</td>
        <td className="num">{formatMoney(v.totalDebit)}</td><td><span className={`badge ${v.status}`}>{STATUS_VI[v.status] ?? v.status}</span></td>
      </tr>
      {open && <tr><td colSpan={6}><LinesTable voucher={v} />
        <button type="button" onClick={() => navStore.go?.('vouchers', undefined, { open: { type: 'voucher', id: v.id } })}>Mở {v.number} ở màn Chứng từ (sửa, duyệt, in)</button></td></tr>}
    </>
  )
}
