import { get } from './api'
import type { AssetCard } from './bookform'
import { FormButtons } from './FormPrint'
import { addMoney } from './money'
import { loadFormPrint } from './printdata'
import { handoverForm } from './voucherform'

interface Hist { department: string; custodian: string | null; location: string | null; startDate: string; endDate: string | null; note: string | null }

/** Biên bản giao nhận tài sản (01-TSCĐ) của lần bàn giao hiện tại: bên giao là nơi giữ trước đó, nguyên giá theo thẻ tài sản tại ngày giao. */
export function HandoverButtons({ assetId, code }: { assetId: string; code: string }) {
  const load = async () => {
    const hist = await get<Hist[]>(`/assets/${assetId}/assignments`), cur = hist.find(h => h.endDate == null) ?? hist[0]
    if (!cur) throw new Error('Tài sản chưa có lần bàn giao nào để in.')
    const prev = hist.find(h => h !== cur), [card, data] = await Promise.all([get<AssetCard>(`/assets/${assetId}/card?asOf=${cur.startDate}`), loadFormPrint('asset', cur.startDate)])
    const place = (h: Hist) => `${h.department}${h.custodian ? `, ${h.custodian}` : ''}${h.location ? `, vị trí ${h.location}` : ''}`
    return { data, form: handoverForm({ start: cur.startDate, giver: prev ? place(prev) : null, receiver: place(cur), note: cur.note, originalCost: card.costs.length ? addMoney(card.costs.map(c => c.amount)) : null, card }, data) }
  }
  return <FormButtons printLabel="In biên bản bàn giao" label={`Biên bản giao nhận tài sản ${code}`} fileName={`Giao_nhan_${code}`} load={load} />
}
