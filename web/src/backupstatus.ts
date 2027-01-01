/** Nhãn và quy tắc hiển thị của màn Sao lưu: tách CSDL đạt, hồ sơ đính kèm đủ, sẵn sàng phục hồi; tách các mốc tạo, kiểm tra, chép ngoài, diễn tập. */

export interface VerifyRecord { atUtc: string; fileSize: number; fileSha256: string; source: string; databaseValid: boolean; attachmentStatus: string; recoveryReady: boolean; issueCount: number }
export interface BackupRow { fileName: string; size: number; createdAt: string; note: string; backupId: string | null; origin: string | null; attachmentStatus: string | null; issueCount: number
  lastVerify: VerifyRecord | null; lastCopyUtc: string | null; lastDrillUtc: string | null; pinned: boolean }
export interface BackupIssue { kind: string; path: string | null; company: string | null; message: string }

export const originLabel = (o: string | null) => o === 'manual' ? 'Làm tay' : o === 'scheduled' ? 'Theo lịch' : 'Không rõ (bản cũ)'

const ISSUE_NAMES: Record<string, string> = {
  Missing: 'Thiếu tệp', Mismatch: 'Tệp khác sổ', Duplicate: 'Trùng đường dẫn', Extra: 'Tệp ngoài sổ', Unreadable: 'Không đọc được', Corrupt: 'Hỏng trong gói',
  Unverified: 'Chưa xác minh', OldFormat: 'Định dạng cũ', Database: 'Cơ sở dữ liệu',
}
export const issueLabel = (kind: string) => ISSUE_NAMES[kind] ?? kind

/** Tình trạng một bản theo lần kiểm tra đầy đủ gần nhất (không theo phần đầu tệp). */
export function rowState(b: BackupRow): { text: string; tone: 'ok' | 'warn' | 'error' | 'muted' } {
  const v = b.lastVerify
  if (!v) return { text: b.attachmentStatus === 'Incomplete' ? 'Chưa kiểm tra, lúc tạo đã thiếu tệp' : 'Chưa kiểm tra', tone: 'muted' }
  if (!v.databaseValid) return { text: 'Không đạt', tone: 'error' }
  if (v.recoveryReady) return { text: 'Đạt đủ', tone: 'ok' }
  return { text: `CSDL đạt, hồ sơ chưa đủ (${v.issueCount})`, tone: 'warn' }
}

/** Các việc được phép với một kết quả kiểm tra: phục hồi như bản đủ, hoặc chỉ cứu riêng CSDL (phải nhập lý do). */
export function restoreChoice(v: { databaseValid: boolean; recoveryReady: boolean }): 'restore' | 'rescue' | 'none' {
  return !v.databaseValid ? 'none' : v.recoveryReady ? 'restore' : 'rescue'
}

/** Tuổi tính bằng giờ, làm tròn xuống; null khi chưa có mốc. */
export function ageHours(utc: string | null | undefined, now: Date = new Date()): number | null {
  if (!utc) return null
  return Math.max(0, Math.floor((now.getTime() - new Date(utc).getTime()) / 3_600_000))
}

export function ageText(utc: string | null | undefined, now: Date = new Date()): string {
  const h = ageHours(utc, now)
  if (h === null) return 'chưa có'
  return h < 48 ? `${h} giờ trước` : `${Math.floor(h / 24)} ngày trước`
}
