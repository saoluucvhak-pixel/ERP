/** Tình trạng chuyển lãi, lỗ năm trước sang lũy kế (4212 sang 4211) của một năm tài chính, theo máy chủ. */
export interface YearResultRow {
  fiscalYearId: string; yearCode: string; startDate: string; previousYearCode: string | null; balance: string; fromOpeningEntry: boolean; message: string; warning: string | null; fingerprint: string
  state: 'Nothing' | 'NotConfigured' | 'WaitingForLock' | 'FirstPeriodLocked' | 'Ready' | 'Pending' | 'Done' | 'Mismatch'
  lines: { accountCode: string; accountName: string; side: 'D' | 'C'; amount: string; partnerName: string | null }[]
  vouchers: { id: string; number: string; status: string; postingDate: string; amount: string }[]
}

/**
 * Năm nào cần hiện trên màn Kỳ kế toán. Năm chưa bắt đầu, năm không có gì để chuyển hoặc đã khóa kỳ đầu từ lâu thì ẩn, để không nhắc việc không làm được.
 * Chưa khai tài khoản chỉ hiện khi có số dư, vì công ty không tách 421 thì không cần bước này. Đã chuyển xong chỉ hiện ở năm gần nhất.
 * `asked`: người dùng mở đúng mục này từ ô tìm kiếm, nên năm gần nhất luôn hiện kèm lý do chưa có gì để chuyển.
 */
export function yearResultsToShow(rows: YearResultRow[], today: string, asked = false): YearResultRow[] {
  const started = rows.filter(r => r.startDate <= today).sort((a, b) => b.startDate.localeCompare(a.startDate))
  return started.filter((r, i) => ['WaitingForLock', 'Ready', 'Pending', 'Mismatch'].includes(r.state) || (r.state === 'NotConfigured' && Number(r.balance) !== 0) || (i === 0 && (asked || ['Done', 'FirstPeriodLocked'].includes(r.state))))
}
