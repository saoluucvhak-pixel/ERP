import { get, post, type Account, type Period, type TrialBalanceRow } from './api'
import type { ItemRow, JournalBook, PartnerBalances } from './bookform'
import { fiscalParts, type DataChip, type DataColumn, type DateRange, type Row } from './datatable'
import { sameRangeLastYear } from './filter'
import { TYPE_VI } from './labels'
import { lineCode } from './legalform'
import type { NavIntent } from './navIntents'
import type { Run } from './reportrun'

/** Một màn bảng dữ liệu: nguồn là API báo cáo đang có, mỗi dòng trải phẳng thành các ô chữ. */
export interface DataSet { title: string; about: string; dateLabel: string
  /** Số tại ngày cuối của khoảng: ngày đầu không ảnh hưởng. */ atDate?: boolean
  columns: DataColumn[]; selects: { key: string; label: string; nameKey?: string }[]; chips: DataChip[]; groups: string[]
  load: (range: DateRange, periods: Period[]) => Promise<Row[]>
  /** Bấm một dòng để mở nguồn của dòng đó. */ open?: (r: Row, range: DateRange) => { screen: string; intent: NavIntent } | null }

const money = (key: string, header: string, total = true): DataColumn => ({ key, header, kind: 'money', total, width: 18 })
const quantity = (key: string, header: string): DataColumn => ({ key, header, kind: 'quantity', width: 14 })
const date = (key: string, header: string): DataColumn => ({ key, header, kind: 'date', width: 13 })
const text = (key: string, header: string, width?: number): DataColumn => ({ key, header, ...(width ? { width } : {}) })
const has = (...keys: string[]) => (r: Row) => keys.some(k => (r[k] ?? '0') !== '0')
const BALANCE = [money('openingDebit', 'Đầu kỳ Nợ'), money('openingCredit', 'Đầu kỳ Có'), money('periodDebit', 'Phát sinh Nợ'), money('periodCredit', 'Phát sinh Có'), money('closingDebit', 'Cuối kỳ Nợ'), money('closingCredit', 'Cuối kỳ Có')]
const balances = (r: Record<'openingDebit' | 'openingCredit' | 'periodDebit' | 'periodCredit' | 'closingDebit' | 'closingCredit', string>): Row =>
  ({ openingDebit: r.openingDebit, openingCredit: r.openingCredit, periodDebit: r.periodDebit, periodCredit: r.periodCredit, closingDebit: r.closingDebit, closingCredit: r.closingCredit })
const NATURE: Record<string, string> = { Receivable: 'Phải thu', Payable: 'Phải trả' }
const range = (r: DateRange) => `from=${r.from}&to=${r.to}`

interface Aging { code: string; name: string; nature: string; report: { bucketLabels: string[]; rows: { partnerCode: string; partnerName: string; notDue: string; buckets: string[]; net: string; noDueDate: string; dueToday: string; unappliedCredits: string }[] } }
interface Listing { invoiceId: string | null; number: string | null; counterpartyTaxCode: string | null; counterpartyName: string | null; series: string | null; invoiceNo: string | null; invoiceDate: string; postingDate: string; amountBeforeVat: string; vatAmount: string; byRate: { rate: string }[] }
interface AssetRow { code: string; name: string; class: string; status: string; assetAccountCode: string; inServiceDate: string; usefulLifeMonths: number | string; originalCost: string; accumulated: string; netBookValue: string; disposalDate: string | null }
interface StockRow extends ItemRow { warehouseCode: string; unit: string; openingQty: string; inQty: string; outQty: string; closingQty: string }

export const DATASETS: Record<string, DataSet> = {
  dataentries: {
    title: 'Dữ liệu bút toán', about: 'Từng dòng Nợ, Có đã ghi sổ. Không gồm số dư đầu kỳ.', dateLabel: 'ngày ghi sổ',
    columns: [date('postingDate', 'Ngày ghi sổ'), date('documentDate', 'Ngày chứng từ'), text('voucherNumber', 'Số chứng từ', 18), text('type', 'Loại chứng từ', 20), text('description', 'Diễn giải', 40), text('accountCode', 'Tài khoản', 12), text('partnerCode', 'Đối tượng', 14), money('debit', 'Nợ'), money('credit', 'Có')],
    selects: [{ key: 'accountCode', label: 'Tài khoản', nameKey: 'accountName' }, { key: 'partnerCode', label: 'Đối tượng' }, { key: 'type', label: 'Loại chứng từ' }],
    chips: [{ key: 'debit', label: 'Dòng Nợ', test: has('debit') }, { key: 'credit', label: 'Dòng Có', test: has('credit') }, { key: 'late', label: 'Ghi sổ khác ngày chứng từ', test: r => r.postingDate !== r.documentDate }],
    groups: ['accountCode', 'partnerCode', 'type', 'postingDate'],
    load: async (r, periods) => {
      const [books, accounts] = await Promise.all([Promise.all(fiscalParts(periods, r.from, r.to).map(p => get<JournalBook>(`/reports/general-journal?${range(p)}`))), get<Account[]>('/accounts')]), names = new Map(accounts.map(a => [a.code, a.name]))
      return books.flatMap(b => b.rows).map(x => ({ postingDate: x.postingDate, documentDate: x.documentDate, voucherNumber: x.voucherNumber, voucherId: x.voucherId, type: TYPE_VI[x.voucherType] ?? x.voucherType, description: x.description, accountCode: x.accountCode, accountName: names.get(x.accountCode) ?? null, partnerCode: x.partnerCode, debit: x.debit, credit: x.credit }))
    },
    open: r => (r.voucherId ? { screen: 'vouchers', intent: { open: { type: 'voucher', id: r.voucherId } } } : null),
  },
  dataaccounts: {
    title: 'Số dư, phát sinh tài khoản', about: 'Tài khoản chi tiết có số dư hoặc phát sinh trong kỳ.', dateLabel: 'kỳ báo cáo',
    columns: [text('accountCode', 'Tài khoản', 14), text('accountName', 'Tên tài khoản', 40), text('head', 'Tài khoản cấp 1', 14), ...BALANCE],
    selects: [{ key: 'head', label: 'Tài khoản cấp 1' }],
    chips: [{ key: 'moved', label: 'Có phát sinh', test: has('periodDebit', 'periodCredit') }, { key: 'open', label: 'Còn số dư', test: has('closingDebit', 'closingCredit') }, { key: 'still', label: 'Có số dư, không phát sinh', test: r => has('closingDebit', 'closingCredit')(r) && !has('periodDebit', 'periodCredit')(r) }],
    groups: ['head'],
    load: async r => (await get<{ rows: TrialBalanceRow[] }>(`/reports/trial-balance?${range(r)}&rollup=false`)).rows.map(x => ({ accountId: x.accountId ?? null, accountCode: x.accountCode, accountName: x.accountName, head: /^\d{3}/.exec(x.accountCode)?.[0] ?? x.accountCode, ...balances(x) })),
    open: (r, p) => (r.accountId ? { screen: 'ledger', intent: { ledger: { accountId: r.accountId, from: p.from, to: p.to } } } : null),
  },
  datapartners: {
    title: 'Dữ liệu công nợ', about: 'Số dư, phát sinh của từng đối tượng trên các tài khoản phải thu, phải trả.', dateLabel: 'kỳ báo cáo',
    columns: [text('partnerCode', 'Mã', 14), text('partnerName', 'Đối tượng', 36), text('accountCode', 'Tài khoản', 12), text('nature', 'Chiều', 11), ...BALANCE],
    selects: [{ key: 'nature', label: 'Chiều công nợ' }, { key: 'accountCode', label: 'Tài khoản', nameKey: 'accountName' }],
    chips: [{ key: 'open', label: 'Còn số dư', test: has('closingDebit', 'closingCredit') }, { key: 'moved', label: 'Có phát sinh', test: has('periodDebit', 'periodCredit') },
      { key: 'reverse', label: 'Dư ngược chiều', test: r => (r.nature === 'Phải thu' ? has('closingCredit')(r) : has('closingDebit')(r)) }],
    groups: ['nature', 'accountCode', 'partnerCode'],
    load: async r => {
      const accounts = (await get<Account[]>('/accounts')).filter(a => NATURE[a.openItemNature])
      const lists = await Promise.all(accounts.map(async a => ({ a, list: await get<PartnerBalances>(`/reports/partner-balances?accountId=${a.id}&${range(r)}`) })))
      return lists.flatMap(({ a, list }) => list.rows.map(x => ({ accountId: a.id, accountCode: list.accountCode, accountName: list.accountName, nature: NATURE[a.openItemNature], partnerCode: x.partnerCode, partnerName: x.partnerName ?? 'Không ghi đối tượng', ...balances(x) })))
    },
    open: (r, p) => ({ screen: 'ledger', intent: { ledger: { accountId: r.accountId!, from: p.from, to: p.to } } }),
  },
  dataaging: {
    title: 'Dữ liệu tuổi nợ', about: 'Khoản còn nợ của từng đối tượng, chia theo số ngày quá hạn.', dateLabel: 'ngày cuối', atDate: true,
    columns: [text('partnerCode', 'Mã', 14), text('partnerName', 'Đối tượng', 36), text('accountCode', 'Tài khoản', 12), text('nature', 'Chiều', 11), money('noDueDate', 'Chưa khai hạn'), money('notDue', 'Chưa đến hạn'), money('dueToday', 'Đến hạn hôm nay'),
      money('b0', 'Quá hạn 1–30 ngày'), money('b1', 'Quá hạn 31–60 ngày'), money('b2', 'Quá hạn 61–90 ngày'), money('b3', 'Quá hạn trên 90 ngày'), money('unappliedCredits', 'Trả trước, chưa đối trừ'), money('net', 'Còn lại')],
    selects: [{ key: 'nature', label: 'Chiều công nợ' }, { key: 'accountCode', label: 'Tài khoản', nameKey: 'accountName' }],
    chips: [{ key: 'late', label: 'Đang quá hạn', test: has('b0', 'b1', 'b2', 'b3') }, { key: 'late90', label: 'Quá hạn trên 90 ngày', test: has('b3') }, { key: 'nodate', label: 'Chưa khai hạn', test: has('noDueDate') }, { key: 'credit', label: 'Có khoản trả trước', test: has('unappliedCredits') }],
    groups: ['nature', 'accountCode'],
    load: async r => (await get<Aging[]>(`/reports/aging-all?asOf=${r.to}`)).flatMap(a => a.report.rows.map(x => ({ accountCode: a.code, accountName: a.name, nature: NATURE[a.nature] ?? a.nature, partnerCode: x.partnerCode, partnerName: x.partnerName, noDueDate: x.noDueDate, notDue: x.notDue, dueToday: x.dueToday,
      b0: x.buckets[0] ?? null, b1: x.buckets[1] ?? null, b2: x.buckets[2] ?? null, b3: x.buckets[3] ?? null, unappliedCredits: x.unappliedCredits, net: x.net }))),
  },
  datastock: {
    title: 'Dữ liệu tồn kho', about: 'Nhập, xuất, tồn từng vật tư ở từng kho. Số lượng không cộng vì khác đơn vị tính.', dateLabel: 'kỳ báo cáo',
    columns: [text('warehouseCode', 'Kho', 12), text('itemCode', 'Mã vật tư', 14), text('itemName', 'Tên vật tư', 34), text('unit', 'ĐVT', 8), text('accountCode', 'Tài khoản', 11), quantity('openingQty', 'SL đầu kỳ'), money('openingValue', 'Giá trị đầu kỳ'), quantity('inQty', 'SL nhập'), money('inValue', 'Giá trị nhập'),
      quantity('outQty', 'SL xuất'), money('outValue', 'Giá trị xuất'), quantity('closingQty', 'SL cuối kỳ'), money('closingValue', 'Giá trị cuối kỳ'), quantity('pendingOutQty', 'SL xuất chờ tính giá')],
    selects: [{ key: 'warehouseCode', label: 'Kho' }, { key: 'accountCode', label: 'Tài khoản', nameKey: 'accountName' }],
    chips: [{ key: 'left', label: 'Còn tồn', test: has('closingQty') }, { key: 'moved', label: 'Có nhập, xuất', test: has('inQty', 'outQty') }, { key: 'still', label: 'Tồn không luân chuyển', test: r => has('closingQty')(r) && !has('inQty', 'outQty')(r) },
      { key: 'negative', label: 'Tồn âm', test: r => (r.closingQty ?? '').startsWith('-') || (r.closingValue ?? '').startsWith('-') }, { key: 'pending', label: 'Chờ tính giá', test: has('pendingOutQty') }],
    groups: ['warehouseCode', 'accountCode'],
    load: async r => (await get<StockRow[]>(`/reports/inventory-summary?${range(r)}`)).map(x => ({ warehouseCode: x.warehouseCode, itemCode: x.itemCode, itemName: x.itemName, unit: x.unit, accountCode: x.accountCode, accountName: x.accountName, openingQty: x.openingQty, openingValue: x.openingValue,
      inQty: x.inQty, inValue: x.inValue, outQty: x.outQty, outValue: x.outValue, closingQty: x.closingQty, closingValue: x.closingValue, pendingOutQty: x.pendingOutQty })),
  },
  datainvoices: {
    title: 'Dữ liệu hóa đơn GTGT', about: 'Hóa đơn mua vào và bán ra đã ghi sổ.', dateLabel: 'kỳ kê khai',
    columns: [date('invoiceDate', 'Ngày hóa đơn'), date('postingDate', 'Ngày ghi sổ'), text('direction', 'Chiều', 10), text('series', 'Ký hiệu', 12), text('invoiceNo', 'Số hóa đơn', 12), text('partnerName', 'Đối tác', 36), text('taxCode', 'Mã số thuế', 14), text('rate', 'Thuế suất', 11), money('before', 'Tiền trước thuế'), money('vat', 'Tiền thuế')],
    selects: [{ key: 'direction', label: 'Chiều hóa đơn' }, { key: 'partnerName', label: 'Đối tác' }, { key: 'rate', label: 'Thuế suất' }],
    chips: [{ key: 'notax', label: 'Thiếu mã số thuế', test: r => !r.taxCode }, { key: 'down', label: 'Điều chỉnh giảm', test: r => (r.before ?? '').startsWith('-') }, { key: 'month', label: 'Ghi sổ khác tháng hóa đơn', test: r => r.invoiceDate?.slice(0, 7) !== r.postingDate?.slice(0, 7) }],
    groups: ['direction', 'partnerName', 'rate'],
    load: async r => (await Promise.all((['Output', 'Input'] as const).map(async d => (await get<Listing[]>(`/vat/listing?direction=${d}&${range(r)}`)).map(x => ({ invoiceId: x.invoiceId, direction: d === 'Output' ? 'Bán ra' : 'Mua vào', invoiceDate: x.invoiceDate, postingDate: x.postingDate, series: x.series, invoiceNo: x.invoiceNo,
      partnerName: x.counterpartyName, taxCode: x.counterpartyTaxCode, rate: [...new Set(x.byRate.map(b => b.rate))].join(', ') || null, before: x.amountBeforeVat, vat: x.vatAmount }))))).flat(),
  },
  dataassets: {
    title: 'Dữ liệu tài sản', about: 'Nguyên giá, đã khấu hao hoặc phân bổ, giá trị còn lại tại ngày cuối.', dateLabel: 'ngày cuối', atDate: true,
    columns: [text('code', 'Mã', 14), text('name', 'Tên tài sản', 36), text('kind', 'Loại', 12), text('status', 'Tình trạng', 14), text('accountCode', 'Tài khoản', 11), date('inServiceDate', 'Ngày sử dụng'), quantity('months', 'Số tháng'), money('cost', 'Nguyên giá'), money('accumulated', 'Đã khấu hao, phân bổ'), money('left', 'Còn lại'), date('disposalDate', 'Ngày ghi giảm')],
    selects: [{ key: 'kind', label: 'Loại' }, { key: 'status', label: 'Tình trạng' }, { key: 'accountCode', label: 'Tài khoản' }],
    chips: [{ key: 'done', label: 'Đã khấu hao hết, còn dùng', test: r => r.status === 'Đang dùng' && !has('left')(r) }],
    groups: ['kind', 'accountCode', 'status'],
    load: async r => (await get<AssetRow[]>(`/assets/book?asOf=${r.to}`)).map(x => ({ code: x.code, name: x.name, kind: x.class === 'FixedAsset' ? 'TSCĐ' : 'CCDC', status: x.status === 'Disposed' ? 'Đã ghi giảm' : 'Đang dùng', accountCode: x.assetAccountCode, inServiceDate: x.inServiceDate, months: String(x.usefulLifeMonths),
      cost: x.originalCost, accumulated: x.accumulated, left: x.netBookValue, disposalDate: x.disposalDate })),
  },
  dataforms: {
    title: 'Dữ liệu báo cáo tài chính', about: 'Chỉ tiêu của các mẫu B01, B02, B03 công ty đã nạp, bản mới nhất, chạy từ sổ hiện nay. Không có dòng cộng vì các chỉ tiêu gồm lẫn nhau.', dateLabel: 'kỳ báo cáo',
    columns: [text('form', 'Mẫu', 14), text('code', 'Mã số', 9), text('name', 'Chỉ tiêu', 50), money('now', 'Kỳ này', false), money('then', 'Cùng kỳ năm trước', false), text('state', 'Trạng thái mẫu', 14)],
    selects: [{ key: 'form', label: 'Mẫu', nameKey: 'formName' }, { key: 'state', label: 'Trạng thái mẫu' }],
    chips: [{ key: 'value', label: 'Có số', test: has('now', 'then') }, { key: 'broken', label: 'Chưa lập được', test: r => r.error !== null }],
    groups: [],
    load: async r => {
      const defs = await get<{ id: string; code: string; name: string; version: number; status: string }[]>('/report-definitions'), latest = new Map<string, (typeof defs)[number]>(), past = sameRangeLastYear(r)
      for (const d of defs) if (/^(B0[123]|F01)/i.test(d.code) && d.version > (latest.get(d.code)?.version ?? 0)) latest.set(d.code, d)
      const runs = await Promise.all([...latest.values()].sort((a, b) => a.code.localeCompare(b.code)).map(async d => ({ d, run: await post<Run>('/report-runs', { definitionId: d.id, fromDate: r.from, toDate: r.to, compareFrom: past.from, compareTo: past.to }) })))
      return runs.flatMap(({ d, run }) => (run.columns?.length ? [] : run.lines).map(l => ({ form: d.code, formName: d.name, code: lineCode(l), name: l.name, now: l.value, then: l.compareValue, error: l.error, state: d.status === 'Verified' ? 'Đã xác minh' : 'Chưa xác minh', definitionId: d.id })))
    },
    open: (r, p) => ({ screen: 'reports', intent: { report: { definitionId: r.definitionId!, from: p.from, to: p.to } } }),
  },
}
