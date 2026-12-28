import { amountInWords, formatMoney } from './money'
import { PrintJob } from './print'
import { functionalUnit, loadPrint, longDate } from './printdata'
import { PrintDoc } from './printdoc'
import { moneyUnit, type PrintSigner } from './printlayout'

const SIGN = 'Ký, họ tên', STAMP = 'Ký, họ tên, đóng dấu', DOTS = '…………………………………………'
const s = (title: string, note = SIGN): PrintSigner => ({ title, note })

export interface PrintedOrder { id: string; number: string; status: string; requestedDate: string; partnerId: string; amount: string; description: string; beneficiaryName: string | null; beneficiaryAccountNo: string | null; beneficiaryBank: string | null }

/** Ủy nhiệm chi: mỗi lệnh một trang, đủ bên chi, bên thụ hưởng, số tiền bằng số và bằng chữ, nội dung, chữ ký. */
export function UncPrint({ orders, onDone }: { orders: PrintedOrder[]; onDone: () => void }) {
  const stamp = (status: string) => (status === 'Created' ? 'BẢN NHÁP, CHƯA DUYỆT, KHÔNG NỘP NGÂN HÀNG' : status === 'Cancelled' ? 'LỆNH ĐÃ HỦY, KHÔNG NỘP NGÂN HÀNG' : status === 'Approved' ? undefined : 'BẢN SAO, LỆNH ĐÃ GỬI NGÂN HÀNG')
  return <PrintJob onDone={onDone} load={() => Promise.all(orders.map(o => loadPrint('payment', o.id)))} label={orders.length === 1 ? `Ủy nhiệm chi ${orders[0].number}` : `Ủy nhiệm chi, ${orders.length} lệnh`}>{all => <>{orders.map((o, i) => {
    const d = all[i], pay = d.facts.payer, amount = d.money?.foreignAmount ?? d.money?.amount ?? o.amount, unit = d.money?.currency ? moneyUnit(d.money.currency, d.money.currencyName) : functionalUnit(d)
    return <PrintDoc key={o.id} data={d} title="ỦY NHIỆM CHI" stamp={stamp(o.status)} note="chưa đối chiếu với mẫu ủy nhiệm chi của ngân hàng [CẦN XÁC MINH]"
      signers={[s('Người lập'), s('Kế toán trưởng'), s('Chủ tài khoản', STAMP)]} sub={<div className="center">Số: <b>{o.number}</b> · {longDate(o.requestedDate)}</div>}>
      <table><tbody>
        <tr><td><b>Đơn vị trả tiền</b></td><td>{pay?.accountName || d.facts.company.name}</td></tr>
        <tr><td><b>Số tài khoản</b></td><td>{pay?.accountNo ?? DOTS}</td></tr>
        <tr><td><b>Tại ngân hàng</b></td><td>{pay?.bankName ?? DOTS}</td></tr>
        <tr><td><b>Đơn vị nhận tiền</b></td><td>{o.beneficiaryName ?? `${d.facts.partners[o.partnerId]?.name ?? ''} (chưa xác nhận tên chủ tài khoản)`}</td></tr>
        <tr><td><b>Số tài khoản</b></td><td>{o.beneficiaryAccountNo ?? DOTS}</td></tr>
        <tr><td><b>Tại ngân hàng</b></td><td>{o.beneficiaryBank ?? DOTS}</td></tr>
        <tr><td><b>Số tiền bằng số</b></td><td><b>{formatMoney(amount)}</b> {d.money?.currency ?? unit}</td></tr>
        <tr><td><b>Số tiền bằng chữ</b></td><td><i>{amountInWords(amount, unit)}</i></td></tr>
        <tr><td><b>Nội dung</b></td><td className="text">{o.description}</td></tr>
      </tbody></table>
    </PrintDoc>
  })}</>}</PrintJob>
}
