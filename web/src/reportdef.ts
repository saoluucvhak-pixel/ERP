export interface LineInput { code: string; name: string; formula: string | null; indent: number; bold: boolean; note: string | null }
export interface CheckInput { rule: string; message: string }
export interface DefInput { code: string; name: string; category: string; legalReference: string | null; lines: LineInput[]; checks: CheckInput[]; columns?: string[] | null }

export const EMPTY_FORM: DefInput = { code: '', name: '', category: 'Quản trị', legalReference: null, lines: [{ code: '10', name: '', formula: '', indent: 0, bold: false, note: null }], checks: [] }
