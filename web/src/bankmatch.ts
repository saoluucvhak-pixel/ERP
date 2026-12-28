import { addMoney, subMoney } from './money.ts'

export interface MatchRow { id: string; matchGroupId: string | null; statementLineId: string; journalLineId: string; origin: string; score: number; transactionDate: string; amount: string; bankReference: string; voucherNumber: string; bookAmount: string }
export interface MatchGroup { id: string; origin: string; score: number; grouped: boolean; statement: { id: string; date: string; reference: string; amount: string }[]; book: { id: string; number: string; amount: string }[] }

/** Gom các cặp khớp cùng nhóm thành một dòng: mỗi dòng sao kê, mỗi bút toán chỉ hiện một lần. */
export function groupMatches(rows: MatchRow[]): MatchGroup[] {
  const out = new Map<string, MatchGroup>()
  for (const r of rows) {
    const key = r.matchGroupId ?? r.id
    const g = out.get(key) ?? { id: r.id, origin: r.origin, score: r.score, grouped: !!r.matchGroupId, statement: [], book: [] }
    if (!g.statement.some(s => s.id === r.statementLineId)) g.statement.push({ id: r.statementLineId, date: r.transactionDate, reference: r.bankReference, amount: r.amount })
    if (!g.book.some(b => b.id === r.journalLineId)) g.book.push({ id: r.journalLineId, number: r.voucherNumber, amount: r.bookAmount })
    out.set(key, g)
  }
  return [...out.values()]
}

/** Tổng các dòng đang chọn để ghép; máy chủ kiểm lại cùng điều kiện. */
export function matchTotals(statement: string[], book: string[]) {
  const s = addMoney(statement), b = addMoney(book), gap = subMoney(s, b)
  const why = !statement.length ? 'Chọn thêm dòng sao kê.' : !book.length ? 'Chọn thêm bút toán trên sổ.' : new Set([...statement, ...book].map(v => v.startsWith('-'))).size > 1 ? 'Các dòng phải cùng chiều tiền vào hoặc cùng chiều tiền ra.' : gap !== '0' ? 'Tổng hai bên phải bằng nhau.' : ''
  return { statement: s, book: b, gap, ok: !why, why }
}
