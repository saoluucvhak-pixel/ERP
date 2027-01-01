/** Ngày số dư gợi ý khi nhập số dư, tồn kho đầu kỳ (rà soát đợt 23): theo năm tài chính, không tự ép 01/01. */
export interface PeriodLike { fiscalYearId: string; startDate: string; endDate: string }

/**
 * Ngày đầu năm tài chính chứa hôm nay; không có thì ngày đầu năm mở gần nhất trước hôm nay; chưa có năm nào thì để trống.
 * Kèm một câu nhắc: ngày cắt giữa năm hoặc công ty chuyển sang giữa chừng thì đổi ngày theo ngày cắt dữ liệu.
 */
export function suggestOpeningDate(periods: readonly PeriodLike[], today: string): { date: string; hint: string } {
  const years = new Map<string, { start: string; end: string }>()
  for (const p of periods) {
    const y = years.get(p.fiscalYearId)
    years.set(p.fiscalYearId, { start: !y || p.startDate < y.start ? p.startDate : y.start, end: !y || p.endDate > y.end ? p.endDate : y.end })
  }
  const list = [...years.values()].sort((a, b) => a.start.localeCompare(b.start))
  if (list.length === 0) return { date: '', hint: 'Chưa mở năm tài chính nào: mở năm ở màn Thiết lập rồi chọn ngày số dư theo ngày cắt dữ liệu.' }
  const current = list.find(y => y.start <= today && today <= y.end) ?? list.filter(y => y.start <= today).at(-1) ?? list[0]
  return { date: current.start, hint: 'Ngày số dư gợi ý theo ngày đầu năm tài chính; ngày cắt dữ liệu giữa năm thì đổi lại cho đúng.' }
}
