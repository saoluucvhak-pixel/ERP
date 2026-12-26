import { formatDate, formatMoney } from './money.ts'
import { cells, hasValue, isAtDate, valueHeaders, type Run, type RunLine } from './reportrun.ts'

/** Hình thức in của mẫu báo cáo tài chính, chép theo mẫu đăng Công báo: TT 99/2025 (số 1577–1580), TT 133/2016 (số 1103–1106). Chỉ là hình thức, không có công thức. */
export interface LegalForm {
  form: string; law: string; title: string; subtitles: string[]; at: boolean; interim: boolean; trialBalance: boolean
  firstHead: string; dated: 'Phê duyệt' | 'Lập'; signers: string[]
}
export interface LegalHead { label: string; group?: string }
export interface FiscalYear { start: string; end: string }

const TITLES: Record<string, string> = { B01: 'Báo cáo tình hình tài chính', B02: 'Báo cáo kết quả hoạt động kinh doanh', B03: 'Báo cáo lưu chuyển tiền tệ', F01: 'Bảng cân đối tài khoản' }

/** Mẫu pháp định mà một lần chạy mang; null khi mã hoặc căn cứ khai trên mẫu không thuộc hai thông tư này. Bảng thuyết minh B09 nằm trong bản thuyết minh nên không có ở đây. */
export function legalForm(r: Pick<Run, 'code' | 'legalReference'>): LegalForm | null {
  const m = /^(B0[123]|F01)([AB]?)-(DNN|DN)(KLT)?(-GT)?$/i.exec(r.code), ref = r.legalReference ?? ''
  if (!m) return null
  const kind = m[1].toUpperCase(), small = m[3].toUpperCase() === 'DNN', letter = m[2].toLowerCase(), klt = !!m[4]
  if (!(small ? /133\/2016/ : /99\/2025/).test(ref)) return null
  const interim = !small && letter !== '', scope = klt ? 'không đáp ứng' : 'đáp ứng'
  return {
    form: `${small ? kind : kind.replace('B', 'B ')}${letter} - ${m[3].toUpperCase()}${klt ? 'KLT' : ''}`,
    law: small ? 'Ban hành theo Thông tư số 133/2016/TT-BTC ngày 26/8/2016 của Bộ Tài chính' : 'Kèm theo Thông tư số 99/2025/TT-BTC ngày 27 tháng 10 năm 2025 của Bộ trưởng Bộ Tài chính',
    title: TITLES[kind] + (interim && !(kind === 'B03' && letter === 'b') ? ' giữa niên độ' : ''),
    subtitles: [...(interim ? [letter === 'a' ? '(Dạng đầy đủ)' : '(Dạng tóm lược)'] : []), ...(kind === 'B03' && letter !== 'b' ? [`(Theo phương pháp ${m[5] ? 'gián tiếp' : 'trực tiếp'})`] : []),
      ...(kind === 'B01' && !interim ? [`(Áp dụng cho doanh nghiệp ${scope} giả định hoạt động liên tục)`] : [])],
    at: isAtDate(r.code), interim, trialBalance: kind === 'F01', firstHead: !small && kind === 'B01' ? 'TÀI SẢN' : 'CHỈ TIÊU',
    dated: small ? 'Lập' : 'Phê duyệt', signers: [small ? 'Người lập biểu' : 'Người lập', 'Kế toán trưởng', 'Người đại diện theo pháp luật'],
  }
}

const shift = (iso: string, days: number) => new Date(Date.parse(`${iso}T00:00:00Z`) + days * 864e5).toISOString().slice(0, 10)
const monthIndex = (iso: string) => Number(iso.slice(0, 4)) * 12 + Number(iso.slice(5, 7)) - 1
const monthEnd = (iso: string) => shift(iso, 1).endsWith('-01')
/** Ngày này năm trước hay không; cuối tháng 2 của năm nhuận vẫn khớp. */
const lastYear = (now: string, then: string) => monthIndex(now) - monthIndex(then) === 12 && (now.slice(8) === then.slice(8) || (monthEnd(now) && monthEnd(then)))
const span = (from: string, to: string) => `${formatDate(from)} – ${formatDate(to)}`

/** Nhãn cột số. Nhãn của mẫu chỉ dùng khi đúng với kỳ đang in, còn lại ghi ngày thật. */
export function legalHeads(f: LegalForm, r: Run, years: FiscalYear[]): LegalHead[] {
  if (f.trialBalance) return [{ label: 'Số hiệu tài khoản' }, { label: 'Tên tài khoản' }, ...(r.columns ?? []).map(c => {
    const m = /^(.*) (Nợ|Có)$/.exec(c); return m ? { group: m[1] === 'Phát sinh' ? 'Số phát sinh trong kỳ' : m[1], label: m[2] } : { label: c } })]
  const lead = [{ label: f.firstHead }, { label: 'Mã số' }, { label: 'Thuyết minh' }]
  const year = years.find(y => y.start <= r.toDate && r.toDate <= y.end), months = year ? monthIndex(r.toDate) - monthIndex(year.start) + 1 : 0, quarterEnd = !!year && months % 3 === 0 && monthEnd(r.toDate)
  if (f.at) {
    const now = f.interim ? (quarterEnd ? 'Số cuối quý' : null) : year?.end === r.toDate ? 'Số cuối năm' : null
    const then = !r.compareTo || (year && shift(year.start, -1) === r.compareTo) ? 'Số đầu năm' : null
    return [...lead, { label: now ?? `Số tại ${formatDate(r.toDate)}` }, { label: then ?? `Số tại ${formatDate(r.compareTo!)}` }]
  }
  const from = r.fromDate, to = r.toDate, fromStart = year?.start === from
  const official = f.interim ? quarterEnd && (fromStart || monthIndex(to) - monthIndex(from) === 2) : fromStart && year?.end === to
  const now = official ? 'Năm nay' : span(from, to), then = !r.compareFrom || !r.compareTo ? 'Năm trước' : official && lastYear(from, r.compareFrom) && lastYear(to, r.compareTo) ? 'Năm trước' : span(r.compareFrom, r.compareTo)
  const quarter = quarterEnd && year!.start.slice(5) === '01-01' ? `Quý ${months / 3}` : 'Quý này', total = 'Lũy kế từ đầu năm đến cuối quý này'
  const groups: (string | undefined)[] = r.columns?.length ? r.columns.map((c, i) => (i === 0 ? quarter : /^Lũy kế/.test(c) ? total : c)) : [f.interim && fromStart ? total : undefined]
  return [...lead, ...groups.flatMap(group => [{ group, label: now }, { group, label: then }])]
}

/** Nhãn cột số của một bảng trong bản thuyết minh; bảng nằm trong phần kết quả kinh doanh của mẫu ghi "Năm nay", "Năm trước". */
export function noteHeads(r: Run, years: FiscalYear[]): string[] {
  if (r.columns?.length || !/^B09-/i.test(r.code)) return valueHeaders(r)
  const heads = legalHeads({ at: false, interim: false, trialBalance: false, firstHead: '' } as LegalForm, r, years).slice(3).map(h => h.label)
  return r.compareFrom ? heads : heads.slice(0, 1)
}

/**
 * Một mẫu số liệu B09 in thành những bảng nào. Bảng đã khai cột riêng (cuối năm, đầu năm, từng nhóm tài sản) không có cột kỳ so sánh trong mẫu;
 * riêng đối chiếu biến động vốn chủ sở hữu trình bày cả hai năm nên in năm trước rồi năm nay.
 */
export function noteViews(r: Run): { caption: string | null; run: Run }[] {
  if (!r.columns?.length || !r.compareFrom || !r.compareTo) return [{ caption: null, run: r }]
  const now = { ...r, compareFrom: null, compareTo: null }
  if (!/vốn chủ sở hữu/i.test(r.name)) return [{ caption: null, run: now }]
  return [{ caption: 'Năm trước', run: { ...now, fromDate: r.compareFrom, toDate: r.compareTo, lines: r.lines.map(l => ({ ...l, value: l.compareValue, values: l.compareValues })) } }, { caption: 'Năm nay', run: now }]
}

/** Cột Thuyết minh của mẫu là số tham chiếu tới bản thuyết minh (V.1, VI.3a); lời giải thích cách lấy số ghi trên mẫu không phải tham chiếu. */
export const noteRef = (note: string | null) => (/^[IVX]+(\.\d+[a-zđ]?)+$/.test((note ?? '').trim()) ? note!.trim() : '')
/** Dòng tiêu đề của mẫu chỉ có mã nội bộ (H001), không in mã. */
/** Căn cứ, lời giải thích của mẫu khi hiện ra, in và xuất: bỏ phần dẫn số Công báo. Tệp mẫu gốc và mẫu đã lưu giữ nguyên chữ để truy nguồn và để mã băm không đổi. */
export const plainSource = (s: string | null | undefined) => (s ?? '').replace(/\s*\([^()]*công báo[^()]*\)/gi, '').replace(/,?\s*(?<!\p{L})công báo(?: số)?\s*[\d+]+(?:,\s*\d+\+\d+)*/giu, '').trim()

export const lineCode = (l: RunLine) => (/^H\d+$/.test(l.code) && !hasValue(l) ? '' : l.code)
const amount = (v: string | null) => { const s = formatMoney(v); return s.startsWith('-') ? `(${s.slice(1)})` : s }

export function legalRow(f: LegalForm, r: Run, l: RunLine): string[] {
  const values = cells(r, l), full = r.compareFrom || f.trialBalance ? values : values.flatMap(v => [v, null])
  return f.trialBalance ? [l.code === 'TONG' ? '' : l.code, l.name, ...full.map(amount)] : [l.name, lineCode(l), noteRef(l.note), ...full.map(amount)]
}
