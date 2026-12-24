/** Làm nhiều chứng từ lần lượt (gửi duyệt, duyệt, ghi sổ): kết quả từng chứng từ theo trạng thái THẬT trên máy chủ, làm tiếp đúng bước còn thiếu. */
export type BatchStep = 'submit' | 'approve' | 'post'
export interface BatchDoc { id: string; number: string; status: string; rowVersion: number }
/** done: đã tới đích · failed: dừng giữa chừng, đã biết đang ở đâu · unknown: không đọc lại được trạng thái · waiting: chưa chạy (phiên hết hạn, bỏ dở) · skipped: trạng thái không phù hợp */
export interface BatchRow { id: string; number: string; state: 'done' | 'failed' | 'unknown' | 'waiting' | 'skipped'; status: string; error?: string; steps: BatchStep[] }

const NEEDS: Record<BatchStep, string> = { submit: 'Draft', approve: 'Submitted', post: 'Approved' }
const ORDER = ['Draft', 'Submitted', 'Approved', 'Posted']
const REACHED: Record<BatchStep, string> = { submit: 'Submitted', approve: 'Approved', post: 'Posted' }

/** Các bước trong lệnh ban đầu mà chứng từ còn thiếu; null = đang ở trạng thái không đi tiếp được theo lệnh này. */
export function remainingSteps(status: string, steps: BatchStep[]): BatchStep[] | null {
  const at = ORDER.indexOf(status)
  if (at < 0) return null
  const left = steps.filter(s => ORDER.indexOf(REACHED[s]) > at)
  return left.length === 0 ? [] : NEEDS[left[0]] === status ? left : null
}

export interface BatchApi { step: (doc: BatchDoc, step: BatchStep) => Promise<BatchDoc>; read: (id: string) => Promise<BatchDoc>; expired: () => boolean }

export async function runBatch(docs: BatchDoc[], steps: BatchStep[], api: BatchApi, progress?: (rows: BatchRow[]) => void): Promise<BatchRow[]> {
  const rows: BatchRow[] = docs.map(d => ({ id: d.id, number: d.number, state: 'waiting', status: d.status, steps }))
  for (const [i, doc] of docs.entries()) {
    if (api.expired()) break
    const set = (r: Partial<BatchRow>) => { rows[i] = { ...rows[i], ...r }; progress?.([...rows]) }
    const left = remainingSteps(doc.status, steps)
    if (left === null) { set({ state: 'skipped', error: 'Trạng thái không phù hợp với thao tác này.' }); continue }
    let now = doc
    try {
      for (const s of left) now = await api.step(now, s)
      set({ state: 'done', status: now.status })
    } catch (e) {
      const error = e instanceof Error ? e.message : String(e)
      // Lỗi hoặc mất phản hồi: đọc lại trạng thái thật trước khi kết luận, không đoán.
      try {
        const real = await api.read(doc.id)
        set(remainingSteps(real.status, steps)?.length === 0 ? { state: 'done', status: real.status } : { state: 'failed', status: real.status, error })
      } catch { set({ state: 'unknown', status: now.status, error }) }
    }
  }
  return rows
}

export const unfinished = (rows: BatchRow[]) => rows.filter(r => r.state === 'failed' || r.state === 'unknown' || r.state === 'waiting')

export interface BatchPreviewDoc extends BatchDoc { postingDate: string; totalDebit: string }
/** Tách tập đã chọn trước khi chạy: chứng từ đi được theo lệnh này và chứng từ bị loại, đếm theo trạng thái. */
export function splitBatch<T extends BatchPreviewDoc>(docs: T[], steps: BatchStep[]): { go: T[]; out: { status: string; count: number }[] } {
  const go = docs.filter(d => (remainingSteps(d.status, steps)?.length ?? 0) > 0), rest = new Map<string, number>()
  for (const d of docs) if (!go.includes(d)) rest.set(d.status, (rest.get(d.status) ?? 0) + 1)
  return { go, out: [...rest].map(([status, count]) => ({ status, count })) }
}
