import type { PrintData } from './printdata'
import { PrintDoc } from './printdoc'

/** Bản in thử: chữ giả định, đóng dấu rõ để không nhầm với chứng từ. */
export function Sample({ data }: { data: PrintData }) {
  return <PrintDoc data={data} title="BẢN IN THỬ" stamp="MẪU XEM THỬ, KHÔNG PHẢI CHỨNG TỪ" note="dùng để xem cách trình bày" signers={[{ title: 'Người lập', note: 'Ký, họ tên' }, { title: 'Kế toán trưởng', note: 'Ký, họ tên' }, { title: 'Giám đốc', note: 'Ký, họ tên, đóng dấu' }]}>
    <p>Nội dung: ví dụ về độ dài dòng chữ, dấu tiếng Việt và cách xuống dòng khi diễn giải dài hơn một dòng trên khổ giấy đã chọn.</p>
    <table><thead><tr><th>STT</th><th>Diễn giải</th><th>Số lượng</th><th>Số tiền</th></tr></thead>
      <tbody><tr><td className="center">1</td><td>Dòng ví dụ thứ nhất</td><td className="num">1.234,5</td><td className="num">12.345.678</td></tr><tr><td className="center">2</td><td>Dòng ví dụ số âm</td><td className="num">-10</td><td className="num">-1.000.000</td></tr></tbody>
      <tfoot><tr className="total"><td colSpan={3}>Cộng</td><td className="num">11.345.678</td></tr></tfoot></table>
  </PrintDoc>
}
