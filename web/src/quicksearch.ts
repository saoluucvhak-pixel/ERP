import { PURCHASE_REQUEST_STATUS_VI } from './labels.ts'
import type { NavIntent, NavKind } from './navIntents.ts'

/** Một dòng dữ liệu máy chủ trả cho tìm nhanh (`/api/quick-search`). */
export interface QuickHit { id: string; code: string; name: string; note?: string | null; kind?: string | null }
export interface QuickGroup { items: QuickHit[]; total: number }
export interface QuickResult { query: string; error?: string; vouchers?: QuickGroup | null; invoices?: QuickGroup | null; partners?: QuickGroup | null; items?: QuickGroup | null; accounts?: QuickGroup | null; requests?: QuickGroup | null }

export type QuickKind = 'vouchers' | 'invoices' | 'partners' | 'items' | 'accounts' | 'requests'
/** Đích mở của một dòng dữ liệu: màn, chiều mua bán và ý định (mở đúng hồ sơ). */
export interface QuickTarget { screen: string; kind?: NavKind; intent: NavIntent }

/** Tên nhóm và cách mở từng loại dữ liệu. `all`: mở danh sách với chữ đã gõ khi còn nhiều dòng hơn số hiện ra (hóa đơn chia hai chiều nên không có). `sub`: dòng phụ dưới kết quả, mặc định là `note` máy chủ gửi. */
export const QUICK_KINDS: Record<QuickKind, { title: string; screen: string; open: (h: QuickHit, today: string) => QuickTarget; all?: (q: string) => QuickTarget; sub?: (h: QuickHit) => string | null }> = {
  vouchers: { title: 'Chứng từ', screen: 'vouchers', open: h => ({ screen: 'vouchers', intent: { open: { type: 'voucher', id: h.id } } }), all: q => ({ screen: 'vouchers', intent: { search: q } }) },
  invoices: { title: 'Hóa đơn', screen: 'trade', open: h => ({ screen: 'trade', kind: h.kind === 'Purchase' ? 'Purchase' : 'Sales', intent: { open: { type: 'invoice', id: h.id } } }) },
  partners: { title: 'Đối tượng', screen: 'catalog', open: h => ({ screen: 'catalog', intent: { open: { type: 'partner', id: h.id }, search: h.code } }), all: q => ({ screen: 'catalog', intent: { search: q } }) },
  items: { title: 'Vật tư, hàng hóa', screen: 'items', open: h => ({ screen: 'items', intent: { open: { type: 'item', id: h.id }, search: h.code } }), all: q => ({ screen: 'items', intent: { search: q } }) },
  // Tài khoản mở sổ chi tiết từ đầu năm đến hôm nay.
  accounts: { title: 'Tài khoản', screen: 'ledger', open: (h, today) => ({ screen: 'ledger', intent: { ledger: { accountId: h.id, from: `${today.slice(0, 4)}-01-01`, to: today } } }) },
  // Đề nghị mua hàng mở ở khối đề nghị của màn Mua hàng → Thanh toán, dòng được chọn mở sẵn.
  // Dòng phụ ghi ngày và trạng thái bằng tiếng Việt (máy chủ gửi mã trạng thái ở `kind`), để phân biệt nháp, chờ duyệt, đã hủy.
  requests: { title: 'Đề nghị mua hàng', screen: 'procurement', open: h => ({ screen: 'procurement', intent: { open: { type: 'purchaseRequest', id: h.id }, section: 'requests' } }),
    sub: h => [h.note, h.kind ? PURCHASE_REQUEST_STATUS_VI[h.kind as keyof typeof PURCHASE_REQUEST_STATUS_VI] : null].filter(Boolean).join(' · ') || null },
}
/** Dòng phụ hiện dưới một kết quả tìm nhanh. */
export const quickSub = (kind: QuickKind, h: QuickHit) => QUICK_KINDS[kind].sub?.(h) ?? h.note ?? null
export const QUICK_ORDER: QuickKind[] = ['vouchers', 'invoices', 'requests', 'partners', 'items', 'accounts']

/** Các nhóm dữ liệu có dòng, theo thứ tự hiện, chỉ nhóm người dùng mở được màn đích (máy chủ đã lọc theo quyền xem, đây là lớp thứ hai). */
export const quickGroups = (r: QuickResult | null, canOpen: (screen: string) => boolean) =>
  QUICK_ORDER.flatMap(k => { const g = r?.[k]; return g && g.items.length && canOpen(QUICK_KINDS[k].screen) ? [{ kind: k, ...g }] : [] })
