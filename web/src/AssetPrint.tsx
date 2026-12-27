import { get } from './api'
import type { AssetCard } from './bookform'
import { FormButtons } from './FormPrint'
import { addMoney, localDay } from './money'
import { loadFormPrint } from './printdata'
import { disposalForm, handoverForm, repairForm, type RepairPrint } from './voucherform'

interface Hist { department: string; custodian: string | null; location: string | null; startDate: string; endDate: string | null; note: string | null }

/** Biên bản giao nhận tài sản (01-TSCĐ) của lần bàn giao hiện tại: bên giao là nơi giữ trước đó, nguyên giá theo thẻ tài sản tại ngày giao. */
export function HandoverButtons({ assetId, code }: { assetId: string; code: string }) {
  const load = async () => {
    const hist = await get<Hist[]>(`/assets/${assetId}/assignments`), cur = hist.find(h => h.endDate == null) ?? hist[0]
    if (!cur) throw new Error('Tài sản chưa có lần bàn giao nào để in.')
    const prev = hist.find(h => h !== cur), [card, data] = await Promise.all([get<AssetCard>(`/assets/${assetId}/card?asOf=${cur.startDate}`), loadFormPrint('01-TSCĐ', cur.startDate)])
    const place = (h: Hist) => `${h.department}${h.custodian ? `, ${h.custodian}` : ''}${h.location ? `, vị trí ${h.location}` : ''}`
    return { data, form: handoverForm({ start: cur.startDate, giver: prev ? place(prev) : null, receiver: place(cur), note: cur.note, originalCost: card.costs.length ? addMoney(card.costs.map(c => c.amount)) : null, card }, data) }
  }
  return <FormButtons printLabel="In biên bản bàn giao" label={`Biên bản giao nhận tài sản ${code}`} fileName={`Giao_nhan_${code}`} load={load} />
}

const cardAt = (assetId: string, asOf: string) => get<AssetCard>(`/assets/${assetId}/card?asOf=${asOf}`)

/** Biên bản thanh lý (02-TSCĐ) của thẻ đã ghi giảm: nguyên giá, hao mòn theo thẻ tại ngày ghi giảm. */
export function DisposalButtons({ assetId, code, date }: { assetId: string; code: string; date: string }) {
  return <FormButtons printLabel="In biên bản thanh lý" excelLabel="Excel thanh lý" label={`Biên bản thanh lý tài sản ${code}`} fileName={`Thanh_ly_${code}`} load={async () => { const [card, data] = await Promise.all([cardAt(assetId, date), loadFormPrint('02-TSCĐ', date)]); return { data, form: disposalForm(card, data) } }} />
}

/** Biên bản bàn giao sửa chữa (03-TSCĐ) của phiếu thi công đã nghiệm thu. Ngày lấy theo giờ của máy. */
export function RepairButtons({ repair: r }: { repair: RepairPrint & { assetId: string; reportedDate: string } }) {
  const date = localDay(r.endTime) ?? r.reportedDate
  return <FormButtons printLabel="In biên bản bàn giao sửa chữa" excelLabel="Excel bàn giao sửa chữa" label={`Biên bản bàn giao sửa chữa ${r.number}`} fileName={`${r.number}_ban_giao`} load={async () => { const [card, data] = await Promise.all([cardAt(r.assetId, date), loadFormPrint('03-TSCĐ', date)]); return { data, form: repairForm(r, card, data) } }} />
}
