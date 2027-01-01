import { addMoney, formatDate, formatMoney } from './money.ts'
import type { Cell, Column, Section } from './cells.ts'

export interface FxExplainRow { kind: 'Receipt' | 'Payment' | 'Offset' | 'Revaluation'; journalLineId: string | null; accountCode: string; partnerCode: string | null; originNumber: string | null; date: string; dueDate: string | null
  currency: string; foreign: string; bookRate: string | null; before: string; rate: string | null; after: string; discount: string; difference: string; reversal: boolean; voucherId: string | null; voucherNumber: string | null; note: string | null
  /** Phần nợ đã dự phòng giữ nguyên; cumulative: lũy kế chênh lệch đánh giá lại của khoản gốc, chỉ có ở dòng đánh giá lại. */
  keptForeign: string; keptBook: string; cumulative: string | null }
export interface FxReviewRow { kind: 'KeptPart' | 'NotCash'; date: string; voucherId: string | null; voucherNumber: string | null; accountCode: string; partnerCode: string | null; originNumber: string | null; currency: string; foreign: string; amount: string | null; note: string }
interface Missing { accountCode: string; partnerCode: string | null; originNumber: string | null; currency: string; foreign: string; book: string }
export interface FxExplanation { from: string; to: string; functionalCurrency: string; rows: FxExplainRow[]
  totals: { currency: string; realizedGain: string; realizedLoss: string; unrealizedGain: string; unrealizedLoss: string; discountGiven: string; discountReceived: string; rounding: string }[]
  review: FxReviewRow[]
  realizedGain: string; realizedLoss: string; unrealizedGain: string; unrealizedLoss: string; net: string
  excluded: (Missing & { date: string; reason: string; by: string })[]; revaluedAtEnd: boolean; missing: Missing[]
  roundings: { voucherNumber: string; item: string; currency: string; foreign: string; rate: string; amount: string; rounding: string }[]
  checks: { name: string; accounts: string[]; explained: string; ledger: string; difference: string; other: string; otherEntries: { voucherId: string; voucherNumber: string; date: string; description: string; amount: string }[]; closed: string }[]
  sources: { date: string; source: string; rates: { currency: string; debitBalanceRate: string; creditBalanceRate: string }[]; voucherId: string | null; voucherNumber: string | null }[] }

export interface FxStatementLinks { from: string; to: string; regime: string; packageName: string; wholeYear: boolean
  forms: { form: string; name: string; definitionId: string | null; version: number; verified: boolean; errorLines: number
    lines: { code: string; name: string; bold: boolean; column: string | null; value: string | null; realized: string; unrealized: string }[] }[]
  incomeForm: string | null; net: string; reported: string | null; gaps: { amount: string; reason: string }[]; unresolved: string[]; notes: string[] }

/** Những điều phải biết trước khi dùng phần nối tới chỉ tiêu; cùng nội dung ở màn, bản in và Excel. */
export function linkWarnings(l: FxStatementLinks): string[] {
  const missing = l.forms.filter(f => !f.definitionId).map(f => f.form), broken = l.forms.filter(f => f.errorLines > 0)
  return [
    ...l.gaps.map(g => `${formatMoney(g.amount)} chênh lệch tỷ giá không nằm trong lợi nhuận trước thuế của ${l.incomeForm}: ${g.reason}.`),
    ...(l.net !== '0' && l.reported === null ? [l.incomeForm ? `Chỉ tiêu lợi nhuận trước thuế của ${l.incomeForm} đang lỗi nên chưa đối chiếu được chênh lệch tỷ giá với báo cáo kết quả.` : 'Chưa có mẫu báo cáo kết quả nên chưa đối chiếu được chênh lệch tỷ giá với lợi nhuận.'] : []),
    ...(l.unresolved.length ? [`Không tách được phần tỷ giá trong bút toán ${l.unresolved.join(', ')}; phần nối tới chỉ tiêu có thể thiếu.`] : []),
    ...l.notes.map(n => `${n}.`),
    ...(missing.length ? [`Chưa nạp mẫu ${missing.join(', ')} nên chưa nối được tới các mẫu này.`] : []),
    ...(broken.length ? [`Mẫu ${broken.map(f => `${f.form} (${f.errorLines} chỉ tiêu)`).join(', ')} đang có chỉ tiêu lỗi, phần tỷ giá của các chỉ tiêu đó chưa kết luận được.`] : []),
  ]
}
export const LINK_NOTE = 'Đã thực hiện: phần lãi, lỗ trên tài khoản doanh thu, chi phí tài chính và lợi nhuận. Tiền thu, chi và công nợ đã tất toán ghi theo số thật nên không tách riêng.'
export const formLabel = (f: FxStatementLinks['forms'][number]) => `${f.form}${f.verified ? '' : ' (chưa xác minh)'}`

const KIND = { Receipt: 'Thu, đã thực hiện', Payment: 'Chi, đã thực hiện', Offset: 'Bù trừ, đã thực hiện', Revaluation: 'Đánh giá lại' }
export const fxRowVi = (r: Pick<FxExplainRow, 'kind' | 'reversal'>) => KIND[r.kind] + (r.reversal ? ' (đảo)' : '')
/** Phần thực sự được đánh giá lại = giá trị trước trừ phần giữ nguyên. */
export const revaluedPart = (r: FxExplainRow) => addMoney([r.before, neg(r.keptBook)])
export const REVIEW_VI = { KeptPart: 'Phần nợ đã dự phòng', NotCash: 'Tiền không vào tài khoản tiền' }
export const REVIEW_NOTE = 'Bảng này chỉ để xem lại. Phần mềm không tự ghi bút toán điều chỉnh; kế toán trưởng đối chiếu hồ sơ rồi quyết định cách xử lý.'
const neg = (v: string) => v.startsWith('-') ? v.slice(1) : v === '0' ? v : `-${v}`
export const fxNet = (r: { realizedGain: string; realizedLoss: string; unrealizedGain: string; unrealizedLoss: string }) => addMoney([r.realizedGain, r.unrealizedGain, neg(r.realizedLoss), neg(r.unrealizedLoss)])
const n = (header: string): Column => ({ header, numeric: true })
const t = (header: string, width = 14): Column => ({ header, width })

/** Cùng một bộ số cho màn, bản in và Excel. Không có dòng cộng nguyên tệ vì mỗi loại tiền là một đơn vị khác nhau. */
export function fxExport(x: FxExplanation, links: FxStatementLinks | null = null): { subtitle: string; warnings: string[]; columns: Column[]; rows: Cell[][]; totals: Cell[][]; sections: Section[] } {
  const off = x.checks.filter(c => c.difference !== '0')
  const warnings = [
    ...(off.length ? [`Bảng chưa khớp sổ cái: ${off.map(c => `${c.name} lệch ${formatMoney(c.difference)}`).join('; ')}.`] : []),
    ...(x.missing.length ? [`Còn ${x.missing.length} khoản ngoại tệ chưa đánh giá lại tại ngày ${formatDate(x.to)}; số đánh giá lại chưa đủ kỳ.`] : []),
    ...(x.review.length ? [`Có ${x.review.length} dấu hiệu cần xem lại trong dữ liệu đã ghi sổ.`] : []),
    ...(links ? linkWarnings(links) : []),
  ]
  const sections: Section[] = [
    { name: 'Tổng hợp theo loại tiền', columns: [t('Loại tiền'), n('Lãi đã thực hiện'), n('Lỗ đã thực hiện'), n('Lãi đánh giá lại'), n('Lỗ đánh giá lại'), n('Chênh lệch ròng'), n('Chiết khấu cho khách'), n('Chiết khấu được hưởng'), n('Làm tròn')],
      rows: x.totals.map(r => [r.currency, r.realizedGain, r.realizedLoss, r.unrealizedGain, r.unrealizedLoss, fxNet(r), r.discountGiven, r.discountReceived, r.rounding]),
      totals: [['Cộng', x.realizedGain, x.realizedLoss, x.unrealizedGain, x.unrealizedLoss, x.net, addMoney(x.totals.map(r => r.discountGiven)), addMoney(x.totals.map(r => r.discountReceived)), addMoney(x.totals.map(r => r.rounding))]] },
    { name: 'Cần xem lại', columns: [t('Ngày'), t('Dấu hiệu', 28), t('Bút toán'), t('TK'), t('Đối tượng'), t('Chứng từ gốc'), t('Loại tiền'), n('Nguyên tệ'), n('Số tiền, chênh ước tính'), t('Nội dung', 60)],
      rows: x.review.map(e => [e.date, REVIEW_VI[e.kind], e.voucherNumber, e.accountCode, e.partnerCode, e.originNumber, e.currency, e.foreign, e.amount, e.note]) },
    { name: 'Đối chiếu sổ cái', columns: [t('Nhóm', 30), t('Tài khoản'), n('Theo bảng này'), n('Theo sổ cái'), n('Lệch'), n('Phát sinh khác'), n('Đã kết chuyển')],
      rows: x.checks.map(c => [c.name, c.accounts.join(', '), c.explained, c.ledger, c.difference, c.other, c.closed]) },
    { name: 'Chỉ tiêu báo cáo tài chính', columns: [t('Mẫu', 20), t('Mã số'), t('Chỉ tiêu', 44), n('Số trên báo cáo'), n('Do tỷ giá đã thực hiện'), n('Do đánh giá lại')],
      rows: (links?.forms ?? []).flatMap(f => f.lines.map(l => [formLabel(f), l.code, l.column ? `${l.name} [${l.column}]` : l.name, l.value, l.realized, l.unrealized])) },
    { name: 'Khoản không đánh giá lại', columns: [t('Ngày'), t('TK'), t('Đối tượng'), t('Chứng từ gốc'), t('Loại tiền'), n('Nguyên tệ'), n('Giá trị ghi sổ'), t('Lý do', 36), t('Người chọn', 24)],
      rows: x.excluded.map(e => [e.date, e.accountCode, e.partnerCode, e.originNumber, e.currency, e.foreign, e.book, e.reason, e.by]) },
    { name: 'Khoản chưa đánh giá lại', columns: [t('TK'), t('Đối tượng'), t('Chứng từ gốc'), t('Loại tiền'), n('Nguyên tệ'), n('Giá trị ghi sổ')], rows: x.missing.map(e => [e.accountCode, e.partnerCode, e.originNumber, e.currency, e.foreign, e.book]) },
    { name: 'Làm tròn', columns: [t('Bút toán'), t('Khoản'), t('Loại tiền'), n('Nguyên tệ'), n('Tỷ giá'), n('Số ghi sổ'), n('Làm tròn')], rows: x.roundings.map(e => [e.voucherNumber, e.item, e.currency, e.foreign, e.rate, e.amount, e.rounding]) },
    { name: 'Nguồn tỷ giá', columns: [t('Ngày'), t('Nguồn', 36), t('Loại tiền'), n('Tỷ giá số dư Nợ'), n('Tỷ giá số dư Có'), t('Bút toán')], rows: x.sources.flatMap(s => s.rates.map(r => [s.date, s.source, r.currency, r.debitBalanceRate, r.creditBalanceRate, s.voucherNumber])) },
  ]
  // Không có ghi chú nào thì bỏ cột, để bảng vừa một khổ ngang.
  const notes = x.rows.some(r => r.note), kept = x.rows.some(r => r.keptBook !== '0'), revalued = x.rows.some(r => r.cumulative !== null)
  const blank = kept ? [null, null, null] : []
  return {
    subtitle: `Từ ngày ${formatDate(x.from)} đến ngày ${formatDate(x.to)}. Đơn vị: ${x.functionalCurrency}. Chênh lệch ròng ${formatMoney(x.net)}`, warnings,
    columns: [t('Chứng từ gốc'), t('Đối tượng'), t('Loại', 24), t('Ngày'), t('TK'), t('Hạn'), t('Loại tiền'), n('Nguyên tệ'), n('Tỷ giá ghi sổ'), n('Giá trị trước'), ...(kept ? [n('Nguyên tệ giữ nguyên'), n('Giá trị giữ nguyên'), n('Giá trị được đánh giá')] : []), n('Tỷ giá áp dụng'), n('Giá trị sau'), n('Chiết khấu'), n('Chênh lệch'), ...(revalued ? [n('Lũy kế đánh giá lại')] : []), t('Bút toán'), ...(notes ? [t('Ghi chú', 36)] : [])],
    rows: x.rows.map(r => [r.originNumber, r.partnerCode, fxRowVi(r), r.date, r.accountCode, r.dueDate, r.currency, r.foreign, r.bookRate, r.before, ...(kept ? r.kind === 'Revaluation' ? [r.keptForeign, r.keptBook, revaluedPart(r)] : blank : []), r.rate, r.after, r.discount, r.difference, ...(revalued ? [r.cumulative] : []), r.voucherNumber, ...(notes ? [r.note] : [])]),
    totals: x.rows.length ? [['Cộng', '', '', '', '', '', '', null, null, null, ...blank, null, null, addMoney(x.rows.map(r => r.discount)), addMoney(x.rows.map(r => r.difference)), ...(revalued ? [null] : []), '', ...(notes ? [''] : [])]] : [],
    sections: sections.filter(s => s.rows.length > 0),
  }
}
