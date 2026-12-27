import { askForm } from './ask'
import { today } from './money'

/** Hỏi thông tin để đưa số của một kỳ vào sổ nghĩa vụ thuế: cơ quan thuế quản lý, ngày, số tham chiếu (tờ khai, mã giao dịch) và hạn nộp nếu có. */
export async function askDeclare(title: string, note: string): Promise<{ authority: string; date: string; reference: string; dueDate: string | null } | null> {
  const a = await askForm({ title, note, ok: 'Ghi vào sổ nghĩa vụ thuế', fields: [
    { key: 'authority', label: 'Cơ quan thuế quản lý' }, { key: 'date', label: 'Ngày ghi nhận', type: 'date', initial: today() },
    { key: 'reference', label: 'Số tham chiếu (tờ khai, mã giao dịch)' }, { key: 'dueDate', label: 'Hạn nộp', type: 'date', optional: true }] })
  return a ? { authority: a.authority, date: a.date, reference: a.reference, dueDate: a.dueDate || null } : null
}
