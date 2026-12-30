import { csvCell } from './money.ts'

export interface TransferRow { number: string; beneficiaryName: string; beneficiaryAccountNo: string; beneficiaryBank: string; amount: string; description: string }

/**
 * Nội dung tệp CSV chuyển tiền (dấu chấm phẩy, CRLF). Số tài khoản thụ hưởng bọc ngoặc kép như mọi ô chữ, không thêm dấu nháy đơn ở đầu:
 * ngân hàng đọc tệp như văn bản nên dấu nháy thành một phần của số tài khoản.
 */
export function transferCsv(rows: TransferRow[], currency: string | null): string {
  const q = csvCell
  return ['STT;Số UNC;Tên người thụ hưởng;Số tài khoản;Ngân hàng;Số tiền;Loại tiền;Nội dung']
    .concat(rows.map((p, i) => [i + 1, p.number, q(p.beneficiaryName), q(p.beneficiaryAccountNo), q(p.beneficiaryBank), p.amount.replace('.', ','), currency ?? 'VND', q(p.description)].join(';')))
    .join('\r\n')
}
