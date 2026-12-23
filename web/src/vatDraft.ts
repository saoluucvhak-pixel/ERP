/** Dự thảo tờ khai GTGT: đưa số tính từ hóa đơn đã ghi sổ vào các dòng, không đè số người lập đã gõ. */
export interface Suggestion { measure: string; vatRate: string | null; notTaxed: boolean; amount: string }
export interface DraftLine { code: string; label: string; amount: string; measure: string; rate: string }

const LABEL: Record<string, string> = { InputAmountBeforeVat: 'Hàng hóa, dịch vụ mua vào', InputVat: 'Thuế GTGT mua vào', OutputAmountBeforeVat: 'Hàng hóa, dịch vụ bán ra', OutputVat: 'Thuế GTGT bán ra' }
const num = (s: string) => s.trim().replace(/\./g, '').replace(',', '.')
const same = (l: DraftLine, s: Suggestion) => l.measure === s.measure && s.vatRate != null && l.rate.trim() !== '' && Number(num(l.rate)) === Number(s.vatRate)

export function applySuggestions(lines: DraftLine[], found: Suggestion[], show: (v: string) => string): DraftLine[] {
  const filled = lines.map(l => {
    if (l.amount.trim()) return l
    const s = found.find(x => same(l, x))
    return s ? { ...l, amount: show(s.amount) } : l
  })
  // Phần không chịu thuế không có thuế suất để đối chiếu lại, nên dòng đó để "không so với sổ" (nếu không sẽ bị hiểu là mọi thuế suất).
  const extra = found.filter(s => !filled.some(l => same(l, s)) && !(s.notTaxed && filled.some(l => l.label === `${LABEL[s.measure]} không chịu thuế`)))
    .map(s => ({ code: '', label: s.notTaxed ? `${LABEL[s.measure]} không chịu thuế` : `${LABEL[s.measure]} ${show(s.vatRate!)}%`, amount: show(s.amount), measure: s.notTaxed ? 'None' : s.measure, rate: s.notTaxed ? '' : show(s.vatRate!) }))
  return [...filled.filter(l => l.code || l.label || l.amount), ...extra]
}
