export interface AskField { key: string; label: string; /** money: số tiền; signed-money: nhận số âm; quantity: số lượng, tỷ lệ ("1.500" phải hỏi lại). Cả ba tách nhóm nghìn khi rời ô. */ type?: 'text' | 'date' | 'password' | 'textarea' | 'money' | 'signed-money' | 'quantity'; initial?: string; optional?: boolean; /** Trả lời lỗi hiện ngay tại ô, hoặc null nếu hợp lệ. */ check?: (value: string) => string | null }
export interface AskOptions { title: string; note?: string; fields?: AskField[]; ok?: string; cancel?: string; danger?: boolean }
export interface AskRequest { options: AskOptions; resolve: (values: Record<string, string> | null) => void }

/** Lỗi của từng ô; rỗng = gửi được. */
export function askErrors(fields: AskField[], values: Record<string, string>): Record<string, string> {
  const out: Record<string, string> = {}
  for (const f of fields) {
    const v = values[f.key] ?? ''
    const text = f.type === 'password' ? v : v.trim()
    if (!text) { if (!f.optional) out[f.key] = 'Bắt buộc nhập.'; continue }
    if (f.type === 'date' && !/^\d{4}-\d{2}-\d{2}$/.test(text)) { out[f.key] = 'Ngày không hợp lệ.'; continue }
    const e = f.check?.(text)
    if (e) out[f.key] = e
  }
  return out
}

let show: ((r: AskRequest) => void) | null = null
/** AskHost (chỉ có khi đã đăng nhập) đăng ký nơi hiện hộp hỏi. */
export function registerAskHost(fn: ((r: AskRequest) => void) | null) { show = fn }

/** Hỏi trong hộp thoại của ứng dụng; null = người dùng bỏ (hoặc màn đã đóng, hết phiên). */
export function askForm(options: AskOptions): Promise<Record<string, string> | null> {
  return new Promise(resolve => { if (show) show({ options, resolve }); else resolve(null) })
}

/** Câu hỏi đồng ý / thôi. Chỉ true khi người dùng bấm nút đồng ý; Esc, ✕, bấm ra ngoài đều là thôi. */
export const askConfirm = async (title: string, note: string, ok = 'Tiếp tục', danger = false) => (await askForm({ title, note, ok, danger })) !== null

/** Một ô chữ (thường là lý do). Trả chuỗi đã cắt khoảng trắng hai đầu. */
export async function askText(label: string, initial = '', extra: Partial<Omit<AskField, 'key' | 'label' | 'initial'>> & { note?: string } = {}): Promise<string | null> {
  const { note, ...field } = extra
  const clean = label.replace(/\s*:\s*$/, '')
  const r = await askForm({ title: clean, note, fields: [{ key: 'v', label: clean, initial, ...field }] })
  return r ? r.v : null
}

/** Lý do và ngày đảo của một chứng từ. */
export const askReversal = (what: string, postingDate: string) =>
  askForm({ title: `Đảo ${what}`, ok: 'Đảo', danger: true, note: 'Bút toán đảo được ghi vào ngày đảo; chứng từ gốc giữ nguyên trong lịch sử.', fields: [
    { key: 'reason', label: 'Lý do đảo' },
    { key: 'date', label: 'Ngày đảo', type: 'date', initial: postingDate, check: v => (v < postingDate ? 'Ngày đảo không được trước ngày ghi sổ của chứng từ gốc.' : null) }] })
