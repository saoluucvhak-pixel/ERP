import { get } from './api'
import type { AssetCard } from './bookform'
import { FormButton } from './FormPrint'
import { assetCountFill, disposalFill, handoverFill, localDay, repairFill, stockCountFill, type Handover, type RepairFacts } from './formfill'
import { today } from './money'

export interface PrintCountLine { assetId: string; class: 'FixedAsset' | 'Tool'; code: string; name: string; bookDepartment: string | null; result: 'NotCounted' | 'Found' | 'Missing' | 'Damaged'; actualDepartment: string | null; note: string | null; netBookValue: string }
export interface PrintCount { number: string; countDate: string; note: string | null; status: 'Draft' | 'Completed' | 'Cancelled'; lines: PrintCountLine[] }
interface BookRow { id: string; originalCost: string; quantity: string | null; quantityUnit: string | null }
const cardAt = (assetId: string, asOf: string) => get<AssetCard>(`/assets/${assetId}/card?asOf=${asOf}`)

/** Biên bản tổng hợp kiểm kê: tài sản cố định theo mẫu 05-TSCĐ, công cụ dụng cụ đang dùng theo mẫu 05-VT. */
export function CountPrintButton({ count }: { count: PrintCount }) {
  const stamp = count.status === 'Draft' ? 'CHƯA CHỐT' : count.status === 'Cancelled' ? 'ĐÃ HỦY' : undefined
  const split = async (kind: PrintCountLine['class']) => {
    const book = new Map((await get<BookRow[]>(`/assets/book?asOf=${count.countDate}`)).map(r => [r.id, r]))
    return count.lines.filter(l => l.class === kind).map(l => ({ l, b: book.get(l.assetId) }))
  }
  const has = (kind: PrintCountLine['class']) => count.lines.some(l => l.class === kind)
  return <>
    {has('FixedAsset') && <FormButton no="05-TSCĐ" date={count.countDate} label="In biên bản kiểm kê TSCĐ" load={async () => assetCountFill(count.number, count.countDate, (await split('FixedAsset')).map(({ l, b }) => ({ ...l, department: l.bookDepartment, cost: b?.originalCost ?? null })), count.note, stamp)} />}
    {has('Tool') && <FormButton no="05-VT" date={count.countDate} label="In biên bản kiểm kê CCDC" load={async () => { const f = stockCountFill(count.countDate, 'công cụ dụng cụ đang dùng', (await split('Tool')).map(({ l, b }) => { const qty = b?.quantity ?? '1'
      return { name: l.name, code: l.code, unit: b?.quantityUnit ?? '', bookQty: qty, bookValue: l.netBookValue, actualQty: l.result === 'NotCounted' ? null : l.result === 'Missing' ? '0' : qty } }), stamp); return { ...f, head: { ...f.head, so: count.number } } }} />}
  </>
}

/** Biên bản giao nhận theo lần bàn giao hiện tại (mẫu 01-TSCĐ): nguyên giá, hồ sơ và phụ tùng lấy từ thẻ tài sản. */
export function HandoverPrintButton({ assetId, since }: { assetId: string; since: string }) {
  return <FormButton no="01-TSCĐ" date={since} label="In biên bản bàn giao" load={async () => {
    const hist = await get<(Handover & { endDate: string | null })[]>(`/assets/${assetId}/assignments`), now = hist.find(h => h.endDate == null) ?? hist[0]
    if (!now) throw new Error('tài sản chưa có lần bàn giao nào')
    return handoverFill(await cardAt(assetId, today()), now, hist.find(h => h !== now))
  }} />
}

export function DisposalPrintButton({ assetId, date }: { assetId: string; date: string }) {
  return <FormButton no="02-TSCĐ" date={date} label="In biên bản thanh lý" load={async () => disposalFill(await cardAt(assetId, date))} />
}

export function RepairPrintButton({ repair: r }: { repair: RepairFacts & { assetId: string; reportedDate: string } }) {
  const date = localDay(r.endTime ?? r.reportedDate)!
  return <FormButton no="03-TSCĐ" date={date} label="In biên bản bàn giao sửa chữa" load={async () => repairFill(r, await cardAt(r.assetId, date))} />
}
