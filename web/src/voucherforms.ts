import type { Cell, Column } from './cells.ts'
import { addMoney } from './money.ts'
import type { PrintSigner } from './printlayout.ts'

/**
 * Mẫu chứng từ kế toán theo Phụ lục I Thông tư 99/2025/TT-BTC (hiệu lực từ 01/01/2026), chép theo văn bản gốc: tên mẫu, dòng chữ, cột, dòng cộng, chức danh ký.
 * Điều 9 cho doanh nghiệp tham khảo và được thiết kế lại mẫu, nên công ty đổi được cách trình bày ở Thiết lập › Mẫu in. Tệp này không có số liệu.
 *
 * Dòng chữ: `{x}` là chỗ điền, để trống thì in dấu chấm; `{x:ngay}` là ngày, in dạng "05 tháng 03 năm 2026"; dòng bắt đầu bằng `# ` in đậm.
 */
export interface FormTable { key: string; title?: string; columns: Column[]; /** Số dòng trống, hoặc các dòng chữ có sẵn của mẫu khi in trống. */ blank: number | Cell[][]; /** Dòng cộng: nhãn và dấu x; cột số để trống thì lấy tổng. */ total?: Cell[] }
export type FormPart = string | FormTable
export interface VoucherForm {
  no: string; title: string; note?: string; unit: 'Địa chỉ' | 'Bộ phận'; /** Dòng thời gian dưới tên mẫu. */ dated: 'ngày' | 'tháng' | 'quý' | null; meta: ('Quyển số' | 'Số' | 'Nợ' | 'Có' | 'Đơn vị tính')[]
  /** Hình mẫu là khổ ngang. */ wide?: boolean; parts: FormPart[]; signers: PrintSigner[]; /** Có dòng "Ngày… tháng… năm…" trên chỗ ký. */ signDate?: boolean; /** Phần in sau chỗ ký. */ tail?: { parts: FormPart[]; signers?: PrintSigner[] }
}

const SIGN = 'Ký, họ tên', STAMP = 'Ký, họ tên, đóng dấu'
const by = (...titles: string[]): PrintSigner[] => titles.map(t => ({ title: t.replace(/!$/, ''), note: t.endsWith('!') ? STAMP : SIGN }))
const c = (letter: string, header: string, more: Partial<Column> = {}): Column => ({ letter, header, ...more })
const n = (letter: string, header: string): Column => ({ letter, header, numeric: true })
const g = (letter: string, group: string | string[], label: string): Column => ({ letter, header: `${[group].flat().join(', ')}: ${label.toLowerCase()}`, group, label, numeric: true })
const GOODS = 'Tên, nhãn hiệu, quy cách, phẩm chất vật tư, dụng cụ, sản phẩm, hàng hóa'
const day = 'ngày' as const, month = 'tháng' as const, NC = ['Số', 'Nợ', 'Có'] as VoucherForm['meta'], NO = ['Số'] as VoucherForm['meta'], BOOK = ['Quyển số', 'Số', 'Nợ', 'Có'] as VoucherForm['meta']
const board = (last: string, sep = '-') => ['Trưởng ban', 'Ủy viên', 'Ủy viên'].map((role, i) => `${sep} Ông/Bà: {nguoi${i + 1}} Chức vụ: {chucvu${i + 1}} Đại diện: {daidien${i + 1}} ${i === 0 ? last : role}`)

/** Dòng có sẵn của bảng phân bổ khi in mẫu trống. */
const EXPENSES = [['622', 'Chi phí nhân công trực tiếp'], ['623', 'Chi phí sử dụng máy thi công'], ['627', 'Chi phí sản xuất chung'], ['641', 'Chi phí bán hàng'], ['642', 'Chi phí quản lý doanh nghiệp'], ['242', 'Chi phí chờ phân bổ'], ['335', 'Chi phí phải trả'],
  ['241', 'Xây dựng cơ bản dở dang'], ['334', 'Phải trả người lao động'], ['338', 'Phải trả, phải nộp khác']]
const expenseRows = (list: string[][]): Cell[][] => list.map(([code, name], i) => [`${i + 1}`, `TK ${code} - ${name}`])
/** Cột ghi Có của bảng phân bổ nguyên liệu, vật liệu: 152, 153 có giá hạch toán và giá thực tế, 242 chỉ có số phân bổ. Tài khoản khác của công ty thì xếp theo cùng cách. */
export function materialColumns(accounts: { code: string; prepaid: boolean }[]): Column[] {
  let k = 0
  return [c('A', 'STT'), c('B', 'Đối tượng sử dụng (Ghi Nợ các TK)'), ...accounts.flatMap(a => (a.prepaid ? [n(`${++k}`, `Tài khoản ${a.code}`)] : ['Giá hạch toán', 'Giá thực tế'].map(l => g(`${++k}`, `Tài khoản ${a.code}`, l))))]
}
/** Cột của bảng tính và phân bổ khấu hao: mỗi nơi chịu chi phí một cột; tài khoản có nhiều nơi thì gộp dưới tên tài khoản. */
export function depreciationColumns(places: { code: string; name: string }[]): Column[] {
  const many = (code: string) => places.filter(p => p.code === code).length > 1
  return [c('A', 'STT'), c('B', 'Chỉ tiêu'), c('1', 'Tỷ lệ khấu hao (%) hoặc thời gian sử dụng'), g('2', 'Toàn doanh nghiệp', 'Nguyên giá TSCĐ'), g('3', 'Toàn doanh nghiệp', 'Số khấu hao'),
    ...places.map((p, i) => (many(p.code) ? g(`${i + 4}`, `TK ${p.code}`, p.name) : n(`${i + 4}`, `TK ${p.code} ${p.name}`)))]
}
export const DEPRECIATION_ROWS = ['I. Số khấu hao trích tháng trước', 'II. Số KH TSCĐ tăng trong tháng', 'III. Số KH TSCĐ giảm trong tháng', 'IV. Số KH trích tháng này (I + II - III)']
const CASH_COUNT = (who: string): FormPart[] => ['Hôm nay, vào {gio} giờ ngày {ngaykk:ngay}', 'Chúng tôi gồm:', '- Ông/Bà: {ketoan} đại diện kế toán', '- Ông/Bà: {thuquy} đại diện thủ quỹ', '- Ông/Bà: {khac} đại diện {khacdv}', `Cùng tiến hành kiểm kê quỹ ${who} kết quả như sau:`]
const CASH_END: FormPart[] = ['- Lý do: + Thừa: {thua}', '+ Thiếu: {thieu}', '- Kết luận sau khi kiểm kê quỹ: {ketluan}']
const cashSlip = (no: string, title: string, who: string, why: string, signers: PrintSigner[]): VoucherForm => ({ no, title, unit: 'Địa chỉ', dated: day, meta: BOOK, signers, signDate: true,
  parts: [`Họ và tên người ${who} tiền: {nguoi}`, 'Địa chỉ: {diachi}', `${why}: {lydo}`, 'Số tiền: {sotien} (Viết bằng chữ): {bangchu}', 'Kèm theo: {kemtheo} chứng từ gốc'],
  tail: { parts: [`Đã nhận đủ số tiền (viết bằng chữ): {danhan}`, '+ Tỷ giá ngoại tệ (vàng bạc, đá quý): {tygia}', '+ Số tiền quy đổi: {quydoi}', '(Liên gửi ra ngoài phải đóng dấu)'] } })
const stockSlip = (no: string, title: string, asked: string, real: string, parts: string[], signers: PrintSigner[]): VoucherForm => ({ no, title, unit: 'Bộ phận', dated: day, meta: NC, signers, signDate: true, parts: [...parts,
  { key: 'hang', blank: 4, total: [null, 'Cộng', 'x', 'x', 'x', 'x', 'x'], columns: [c('A', 'STT'), c('B', GOODS), c('C', 'Mã số'), c('D', 'Đơn vị tính'), g('1', 'Số lượng', asked), g('2', 'Số lượng', real), n('3', 'Đơn giá'), n('4', 'Thành tiền')] },
  '- Tổng số tiền (viết bằng chữ): {bangchu}', '- Số chứng từ gốc kèm theo: {kemtheo}'] })

export const VOUCHER_FORMS: VoucherForm[] = [
  { no: '01-LĐTL', title: 'Bảng thanh toán tiền lương', unit: 'Bộ phận', dated: month, meta: NO, signDate: true, signers: by('Người lập bảng', 'Kế toán trưởng', 'Giám đốc'), parts: [
    { key: 'luong', blank: 5, total: [null, 'Cộng', 'x', 'x', 'x', null, 'x', null, 'x', null, null, null, null, null, null, null, null, null, null, 'x'], columns: [c('A', 'STT'), c('B', 'Họ và tên'), c('1', 'Ngạch bậc lương hoặc cấp bậc chức vụ'), c('2', 'Hệ số'),
      g('3', 'Lương sản phẩm', 'Số SP'), g('4', 'Lương sản phẩm', 'Số tiền'), g('5', 'Lương thời gian', 'Số công'), g('6', 'Lương thời gian', 'Số tiền'), g('7', 'Nghỉ việc ngừng việc hưởng …% lương', 'Số công'), g('8', 'Nghỉ việc ngừng việc hưởng …% lương', 'Số tiền'),
      n('9', 'Phụ cấp thuộc quỹ lương'), n('10', 'Phụ cấp khác'), n('11', 'Tổng số'), n('12', 'Tạm ứng kỳ I'), g('13', 'Các khoản phải khấu trừ vào lương', 'BHXH'), g('14', 'Các khoản phải khấu trừ vào lương', '…'),
      g('15', 'Các khoản phải khấu trừ vào lương', 'Thuế TNCN phải nộp'), g('16', 'Các khoản phải khấu trừ vào lương', 'Cộng'), g('17', 'Kỳ II được lĩnh', 'Số tiền'), c('C', 'Kỳ II được lĩnh: ký nhận', { group: 'Kỳ II được lĩnh', label: 'Ký nhận' })] },
    'Tổng số tiền (viết bằng chữ): {bangchu}'] },
  { no: '02-LĐTL', title: 'Bảng thanh toán tiền thưởng', unit: 'Bộ phận', dated: 'quý', meta: NO, signDate: true, signers: by('Người lập bảng', 'Kế toán trưởng', 'Giám đốc'), parts: [
    { key: 'thuong', blank: 8, total: [null, 'Cộng', 'x', 'x', null, null, 'x'], columns: [c('A', 'STT'), c('B', 'Họ và tên'), c('C', 'Ngạch bậc lương hoặc cấp bậc chức vụ'), c('1', 'Mức thưởng: xếp loại thưởng', { group: 'Mức thưởng', label: 'Xếp loại thưởng' }), g('2', 'Mức thưởng', 'Số tiền'),
      c('D', 'Ký nhận'), c('E', 'Ghi chú')] }, 'Tổng số tiền (Viết bằng chữ): {bangchu}'] },
  { no: '03-LĐTL', title: 'Bảng thanh toán tiền làm thêm giờ', unit: 'Bộ phận', dated: month, meta: NO, signDate: true, signers: by('Người lập bảng', 'Kế toán trưởng', 'Người duyệt'), parts: [
    { key: 'themgio', blank: 5, total: [null, 'Cộng', null, 'x', 'x', 'x', 'x', 'x', 'x', 'x', null, 'x', null, 'x', null, 'x', null, null, 'x', null, null, 'x'], columns: [c('A', 'STT'), c('B', 'Họ và tên'), c('C', 'Ngạch bậc lương hoặc cấp bậc chức vụ'), n('1', 'Hệ số lương'),
      n('2', 'Hệ số phụ cấp chức vụ'), n('3', 'Cộng hệ số'), n('4', 'Tiền lương tháng'), g('5', 'Mức lương', 'Ngày'), g('6', 'Mức lương', 'Giờ'),
      ...['Làm thêm ngày làm việc', 'Làm thêm ngày thứ bảy, chủ nhật', 'Làm thêm ngày lễ, ngày tết', 'Làm thêm buổi đêm'].flatMap((x, i) => [g(`${7 + i * 2}`, x, 'Số giờ'), g(`${8 + i * 2}`, x, 'Thành tiền')]), n('15', 'Tổng cộng tiền'),
      g('16', 'Số ngày nghỉ bù', 'Số giờ'), g('17', 'Số ngày nghỉ bù', 'Thành tiền'), n('18', 'Số tiền thực được thanh toán'), c('D', 'Người nhận tiền ký tên')] }, 'Tổng số tiền (Viết bằng chữ): {bangchu}'] },
  { no: '04-LĐTL', title: 'Bảng thanh toán tiền thuê ngoài', note: '(Dùng cho thuê nhân công, thuê khoán việc)', unit: 'Bộ phận', dated: null, meta: NO, signDate: true, signers: by('Người đề nghị thanh toán', 'Kế toán trưởng', 'Người duyệt'), parts: [
    'Họ và tên người thuê: {nguoi}', 'Bộ phận (hoặc địa chỉ): {bophan}', 'Đã thuê những công việc sau để: {viec} tại địa điểm: {diadiem} từ ngày {tu} đến ngày {den}',
    { key: 'thue', blank: 5, total: [null, 'Cộng', 'x', 'x', 'x', 'x', null, null, null, 'x'], columns: [c('A', 'STT'), c('B', 'Họ và tên người được thuê'), c('C', 'CCCD/MST TNCN của người được thuê'), c('D', 'Nội dung hoặc tên công việc thuê'), n('1', 'Số công hoặc khối lượng công việc đã làm'),
      n('2', 'Đơn giá thanh toán'), n('3', 'Thành tiền'), n('4', 'Tiền thuế khấu trừ'), n('5=3-4', 'Số tiền còn lại được nhận'), c('E', 'Ký nhận')] },
    'Đề nghị {denghi} cho thanh toán số tiền: {sotien}', 'Số tiền (Viết bằng chữ): {bangchu}', '(Kèm theo {kemtheo} chứng từ kế toán khác)'] },
  { no: '05-LĐTL', title: 'Hợp đồng giao khoán', unit: 'Bộ phận', dated: day, meta: NO, signers: by('Đại diện bên nhận khoán', 'Đại diện bên giao khoán'), parts: ['Họ và tên: {ben1} Chức vụ: {cv1}', 'Đại diện {dd1} bên giao khoán {dv1}', 'Họ và tên: {ben2} Chức vụ: {cv2}',
    'Đại diện {dd2} bên nhận khoán {dv2}', '# CÙNG KÝ KẾT HỢP ĐỒNG GIAO KHOÁN NHƯ SAU:', '# I- Điều khoản chung:', '- Phương thức giao khoán: {a1}', '- Điều kiện thực hiện hợp đồng: {a2}', '- Thời gian thực hiện hợp đồng: {a3}', '- Các điều kiện khác: {a4}',
    '# II- Điều khoản cụ thể:', '1. Nội dung công việc khoán:', '- {b1}', '- {b2}', '2. Trách nhiệm, quyền lợi và nghĩa vụ của người nhận khoán:', '- {c1}', '- {c2}', '3. Trách nhiệm, quyền lợi và nghĩa vụ của bên giao khoán:', '- {d1}', '- {d2}'] },
  { no: '06-LĐTL', title: 'Biên bản thanh lý (nghiệm thu) hợp đồng giao khoán', unit: 'Bộ phận', dated: day, meta: NO, signers: by('Đại diện bên nhận khoán', 'Đại diện bên giao khoán!'), parts: ['Họ và tên: {ben1} Chức vụ: {cv1} Đại diện: {dd1} Bên giao khoán: {dv1}',
    'Họ và tên: {ben2} Chức vụ: {cv2} Đại diện: {dd2} Bên nhận khoán: {dv2}', 'Cùng thanh lý Hợp đồng số {hd} ngày {ngayhd:ngay}', 'Nội dung công việc (ghi trong hợp đồng) đã được thực hiện: {noidung}', 'Giá trị hợp đồng đã thực hiện: {giatri}',
    'Bên {b1} đã thanh toán cho bên {b2} số tiền là {tra} đồng (viết bằng chữ): {trachu}', 'Số tiền bị phạt do bên {b3} vi phạm hợp đồng: {phat} đồng (viết bằng chữ): {phatchu}', 'Số tiền bên {b4} còn phải thanh toán cho bên {b5} là {con} đồng (viết bằng chữ): {conchu}', 'Kết luận: {ketluan}'] },
  { no: '07-LĐTL', title: 'Bảng kê trích nộp các khoản theo lương', unit: 'Bộ phận', dated: month, meta: ['Số', 'Đơn vị tính'], signDate: true, signers: by('Người lập bảng', 'Kế toán trưởng', 'Giám đốc'), parts: [
    { key: 'trich', blank: 4, total: [null, 'Cộng'], columns: [c('A', 'STT'), c('B', 'Số tháng trích BHXH, BHYT, BHTN, KPCĐ'), n('1', 'Tổng quỹ lương trích BHXH, BHYT, BHTN, KPCĐ'), g('2', 'BHXH, BHYT, BHTN', 'Tổng số'), g('3', ['BHXH, BHYT, BHTN', 'Trong đó:'], 'Trích vào chi phí'),
      g('4', ['BHXH, BHYT, BHTN', 'Trong đó:'], 'Trừ vào lương'), g('5', 'KPCĐ', 'Tổng số'), g('6', 'KPCĐ', 'Số phải nộp công đoàn cấp trên'), g('7', 'KPCĐ', 'Số được để lại chi tại đơn vị')] }] },
  { no: '08-LĐTL', title: 'Bảng phân bổ tiền lương và các khoản trích theo lương', unit: 'Bộ phận', dated: month, meta: NO, signDate: true, signers: by('Người lập bảng', 'Kế toán trưởng'), parts: [
    { key: 'phanbo', blank: expenseRows(EXPENSES), total: [null, 'Cộng:'], columns: [c('A', 'Số TT'), { ...c('B', 'Đối tượng sử dụng (Ghi Nợ các Tài khoản)'), width: 36 }, ...['Lương', 'Các khoản khác', 'Cộng Có TK 334'].map((l, i) => g(`${i + 1}`, ['Ghi Có Tài khoản', 'TK 334 - Phải trả người lao động'], l)),
      ...['Kinh phí công đoàn', 'Bảo hiểm xã hội', 'Bảo hiểm y tế', 'Bảo hiểm thất nghiệp', 'Cộng Có TK 338 (3382, 3383, 3384, 3386)'].map((l, i) => g(`${i + 4}`, ['Ghi Có Tài khoản', 'TK 338 - Phải trả, phải nộp khác'], l)), g('9', 'Ghi Có Tài khoản', 'TK 335 Chi phí phải trả'), n('10', 'Tổng cộng')] }] },

  stockSlip('01-VT', 'Phiếu nhập kho', 'Theo chứng từ', 'Thực nhập', ['- Họ và tên người giao: {nguoi}', '- Theo {theo} số {so} ngày {ngaygoc:ngay} của {cua}', 'Nhập tại kho: {kho} địa điểm: {diadiem}'],
    [...by('Người lập phiếu', 'Người giao hàng', 'Thủ kho'), { title: 'Kế toán trưởng', note: 'Hoặc bộ phận có nhu cầu nhập\nKý, họ tên' }]),
  stockSlip('02-VT', 'Phiếu xuất kho', 'Yêu cầu', 'Thực xuất', ['- Họ và tên người nhận hàng: {nguoi} Địa chỉ (bộ phận): {diachi}', '- Lý do xuất kho: {lydo}', '- Xuất tại kho (ngăn lô): {kho} Địa điểm: {diadiem}'],
    [...by('Người lập phiếu', 'Người nhận hàng', 'Thủ kho'), { title: 'Kế toán trưởng', note: 'Hoặc bộ phận có nhu cầu nhập\nKý, họ tên' }, ...by('Giám đốc')]),
  { no: '03-VT', title: 'Biên bản kiểm nghiệm', note: 'Vật tư, công cụ, sản phẩm, hàng hóa', unit: 'Bộ phận', dated: day, meta: NO, signers: by('Đại diện bộ phận có nhu cầu kiểm nghiệm', 'Đại diện bộ phận cung cấp dịch vụ kiểm nghiệm'), parts: ['- Căn cứ {cancu} số {so} ngày {ngaygoc:ngay} của {cua}',
    'Ban kiểm nghiệm gồm:', ...board('Trưởng ban', '+'), 'Đã kiểm nghiệm các loại:',
    { key: 'hang', blank: 5, columns: [c('A', 'Số TT'), c('B', 'Tên nhãn hiệu, quy cách vật tư, công cụ, sản phẩm, hàng hóa'), c('C', 'Mã số'), c('D', 'Phương thức kiểm nghiệm'), c('E', 'Đơn vị tính'), n('1', 'Số lượng theo chứng từ'), g('2', 'Kết quả kiểm nghiệm', 'Số lượng đúng quy cách, phẩm chất'),
      g('3', 'Kết quả kiểm nghiệm', 'Số lượng không đúng quy cách, phẩm chất'), c('F', 'Ghi chú')] }, 'Ý kiến của Ban kiểm nghiệm: {ykien}'] },
  { no: '04-VT', title: 'Bảng kê chi tiết vật tư còn lại cuối kỳ', unit: 'Bộ phận', dated: day, meta: NO, signers: by('Phụ trách bộ phận sử dụng'), parts: ['Bộ phận sử dụng: {bophan}',
    { key: 'vattu', blank: 8, columns: [c('A', 'Số TT'), c('B', 'Tên, nhãn hiệu, quy cách, phẩm chất vật tư'), c('C', 'Mã số'), c('D', 'Đơn vị tính'), g('1', 'Số lượng', 'Tổng'), g('2', 'Số lượng', 'Để lại sử dụng'), g('3', 'Số lượng', 'Nhập lại kho')] }] },
  { no: '05-VT', title: 'Biên bản tổng hợp kiểm kê vật tư, công cụ, sản phẩm, hàng hóa', unit: 'Bộ phận', dated: null, meta: NO, signDate: true,
    signers: [{ title: 'Giám đốc', note: 'Ý kiến giải quyết số chênh lệch\nKý, họ tên' }, ...by('Kế toán trưởng', 'Thủ kho', 'Trưởng ban/Chủ tịch Hội đồng kiểm kê')],
    parts: ['- Thời điểm kiểm kê: {gio} giờ ngày {ngaykk:ngay}', '- Ban kiểm kê/Hội đồng kiểm kê gồm:', ...board('Trưởng ban/Chủ tịch Hội đồng', ''), '- Đã kiểm kê kho có những mặt hàng dưới đây:',
      { key: 'hang', blank: 5, total: [null, 'Cộng', 'x', 'x', 'x', 'x', null, 'x', null, 'x', null, 'x', null, 'x', 'x', 'x'], columns: [c('A', 'STT'), c('B', 'Tên, nhãn hiệu, quy cách vật tư, dụng cụ, …'), c('C', 'Mã số'), c('D', 'Đơn vị tính'), n('1', 'Đơn giá'),
        ...([['Theo sổ kế toán'], ['Theo kiểm kê'], ['Chênh lệch', 'Thừa'], ['Chênh lệch', 'Thiếu']]).flatMap((x, i) => [g(`${2 + i * 2}`, x, 'Số lượng'), g(`${3 + i * 2}`, x, 'Thành tiền')]), ...['Còn tốt 100%', 'Kém phẩm chất', 'Mất phẩm chất'].map((l, i) => g(`${10 + i}`, 'Phẩm chất', l))] }] },
  { no: '06-VT', title: 'Bảng kê mua hàng', unit: 'Bộ phận', dated: day, meta: BOOK, signers: by('Người mua', 'Kế toán trưởng', 'Người duyệt mua'), parts: ['- Họ và tên người mua: {nguoi}', '- Bộ phận (phòng, ban): {bophan}',
    { key: 'hang', blank: 6, total: [null, 'Cộng', 'x', 'x', 'x', 'x'], columns: [c('A', 'STT'), c('B', 'Tên, quy cách, phẩm chất hàng hóa (vật tư, công cụ...)'), c('C', 'Địa chỉ mua hàng'), c('D', 'Đơn vị tính'), n('1', 'Số lượng'), n('2', 'Đơn giá'), n('3', 'Thành tiền')] },
    'Tổng số tiền (Viết bằng chữ): {bangchu}', '* Ghi chú: {ghichu}'] },
  { no: '07-VT', title: 'Bảng phân bổ nguyên liệu, vật liệu, công cụ, dụng cụ', unit: 'Bộ phận', dated: month, meta: NO, signDate: true, signers: by('Người lập biểu', 'Kế toán trưởng'), parts: [
    { key: 'phanbo', blank: expenseRows([['621', 'Chi phí nguyên liệu, vật liệu trực tiếp'], ...EXPENSES.slice(1, 6)]), total: [null, 'Cộng'], columns: materialColumns([{ code: '152', prepaid: false }, { code: '153', prepaid: false }, { code: '242', prepaid: true }]) }] },

  { no: '01-BH', title: 'Bảng thanh toán hàng đại lý, ký gửi', unit: 'Địa chỉ', dated: day, meta: BOOK, signers: [...by('Giám đốc đơn vị gửi hàng đại lý (ký gửi)!', 'Kế toán trưởng đơn vị gửi hàng đại lý (ký gửi)', 'Người lập bảng thanh toán', 'Kế toán trưởng đơn vị nhận bán hàng đại lý', 'Giám đốc đơn vị nhận bán hàng đại lý!')],
    parts: ['Căn cứ Hợp đồng số {hd} ngày {ngayhd:ngay} về việc bán hàng đại lý (ký gửi),', 'Chúng tôi gồm:', '- Ông/Bà {ong1} chức vụ {cv1} Đại diện {dd1} có hàng đại lý (ký gửi).', '- Ông/Bà {ong2} chức vụ {cv2} Đại diện {dd2}',
      '- Ông/Bà {ong3} chức vụ {cv3} Đại diện {dd3} nhận bán hàng đại lý (ký gửi).', '- Ông/Bà {ong4} chức vụ {cv4} Đại diện đơn vị {dd4}', 'I- Thanh quyết toán số hàng đại lý từ ngày {tu} đến ngày {den} như sau:',
      { key: 'hang', blank: 4, total: [null, 'Cộng', 'x', 'x', 'x', 'x', 'x', 'x', null, 'x'], columns: [c('A', 'Số TT'), c('B', 'Tên, quy cách, phẩm chất sản phẩm (hàng hóa)'), c('C', 'Đơn vị tính'), n('1', 'Số lượng tồn đầu kỳ'), n('2', 'Số lượng nhận trong kỳ'), n('3 = 1+2', 'Tổng số'),
        g('4', 'Số hàng đã bán trong kỳ', 'Số lượng'), g('5', 'Số hàng đã bán trong kỳ', 'Đơn giá'), g('6', 'Số hàng đã bán trong kỳ', 'Thành tiền'), n('7 = 3 - 4', 'Số lượng tồn cuối kỳ')] },
      'II- Số tiền còn nợ của các kỳ trước: {no}', 'III- Số tiền phải thanh toán đến kỳ này: (III = II + Cột 6) {phaitra}', 'IV- Số tiền được nhận lại: {nhanlai}', '+ Hoa hồng: {hoahong}', '+ Thuế nộp hộ: {thue}', '+ Chi phí (nếu có): {chiphi}', '+ {khac}',
      'V- Số tiền thanh toán kỳ này:', '+ Tiền mặt: {tienmat}', '+ Séc: {sec}', 'VI- Số tiền nợ lại (VI = III - IV - V): {conno}', '* Ghi chú: {ghichu}'] },
  { no: '02-BH', title: 'Thẻ quầy hàng', unit: 'Địa chỉ', dated: null, meta: [], signers: [{ title: 'Người lập', note: 'Ký, họ và tên' }], parts: ['Ngày lập thẻ: {ngaylap} Tờ số: {to}', '- Tên hàng: {hang} Quy cách: {quycach}', '- Đơn vị tính: {dvt} Đơn giá: {dongia}',
    { key: 'the', blank: 12, total: [null, 'Cộng'], columns: [c('A', 'Ngày tháng'), c('B', 'Tên người bán hàng'), n('1', 'Số lượng tồn đầu ngày (ca)'), n('2', 'Số lượng nhập từ kho trong ngày (ca)'), n('3', 'Số lượng nhập khác trong ngày (ca)'), n('4 = 1+2+3', 'Cộng tồn đầu ngày (ca) và nhập trong ngày (ca)'),
      g('5', 'Xuất bán', 'Lượng'), g('6', 'Xuất bán', 'Tiền'), g('7', 'Xuất khác', 'Lượng'), g('8', 'Xuất khác', 'Tiền'), n('9 = 4-5-7', 'Số lượng tồn cuối ngày (ca)')] }] },

  cashSlip('01-TT', 'Phiếu thu', 'nộp', 'Lý do nộp', by('Giám đốc!', 'Kế toán trưởng', 'Người nộp tiền', 'Người lập phiếu', 'Thủ quỹ')),
  cashSlip('02-TT', 'Phiếu chi', 'nhận', 'Lý do chi', by('Giám đốc!', 'Kế toán trưởng', 'Thủ quỹ', 'Người lập phiếu', 'Người nhận tiền')),
  { no: '03-TT', title: 'Giấy đề nghị tạm ứng', unit: 'Bộ phận', dated: day, meta: NO, signers: by('Giám đốc', 'Kế toán trưởng', 'Phụ trách bộ phận', 'Người đề nghị tạm ứng'),
    parts: ['Kính gửi: {kinhgui}', 'Tên tôi là: {nguoi}', 'Địa chỉ: {diachi}', 'Đề nghị cho tạm ứng số tiền: {sotien} (Viết bằng chữ): {bangchu}', 'Lý do tạm ứng: {lydo}', 'Thời hạn thanh toán: {han}'] },
  { no: '04-TT', title: 'Giấy thanh toán tiền tạm ứng', unit: 'Bộ phận', dated: day, meta: NC, signers: by('Giám đốc', 'Kế toán trưởng', 'Kế toán thanh toán', 'Người đề nghị thanh toán'), parts: ['- Họ và tên người thanh toán: {nguoi}', '- Bộ phận (hoặc địa chỉ): {bophan}',
    '- Số tiền tạm ứng được thanh toán theo bảng dưới đây:', { key: 'tamung', columns: [c('A', 'Diễn giải'), n('1', 'Số tiền')], blank: [['I. Số tiền tạm ứng'], ['1. Số tạm ứng các kỳ trước chưa chi hết'], ['2. Số tạm ứng kỳ này:'], ['- Phiếu chi số ………… ngày …………'], ['- Phiếu chi số ………… ngày …………'],
      ['- …'], ['II. Số tiền đã chi'], ['1. Chứng từ số ………… ngày …………'], ['2. …'], ['III. Chênh lệch'], ['1. Số tạm ứng chi không hết (I - II)'], ['2. Chi quá số tạm ứng (II - I)']] }] },
  { no: '05-TT', title: 'Giấy đề nghị thanh toán', unit: 'Địa chỉ', dated: day, meta: [], signers: by('Người đề nghị thanh toán', 'Phụ trách bộ phận', 'Kế toán trưởng', 'Người duyệt'),
    parts: ['Kính gửi: {kinhgui}', 'Họ và tên người đề nghị thanh toán: {nguoi}', 'Bộ phận (Hoặc địa chỉ): {bophan}', 'Nội dung thanh toán: {noidung}', 'Số tiền: {sotien} (Viết bằng chữ): {bangchu}', '(Kèm theo {kemtheo} chứng từ gốc).'] },
  { no: '06-TT', title: 'Biên lai thu tiền', unit: 'Địa chỉ', dated: day, meta: ['Quyển số', 'Số'], signers: by('Người nộp tiền', 'Người thu tiền'), parts: ['- Họ và tên người nộp: {nguoi}', '- Địa chỉ: {diachi}', '- Nội dung thu: {lydo}', '- Số tiền thu: {sotien} (Viết bằng chữ): {bangchu}'] },
  { no: '07-TT', title: 'Bảng kê vàng tiền tệ', unit: 'Bộ phận', dated: null, meta: ['Quyển số', 'Số'], signDate: true, signers: by('Kế toán trưởng', 'Người nộp (nhận)', 'Thủ quỹ', 'Người kiểm nghiệm'), parts: ['(Đính kèm phiếu {phieu} ngày {ngayphieu:ngay})',
    { key: 'vang', blank: 6, total: [null, 'Cộng', 'x', 'x', 'x', null, 'x'], columns: [c('A', 'STT'), c('B', 'Tên, loại, qui cách phẩm chất'), c('C', 'Đơn vị tính'), n('1', 'Số lượng'), n('2', 'Đơn giá'), n('3', 'Thành tiền'), c('D', 'Ghi chú')] }] },
  { no: '08a-TT', title: 'Bảng kiểm kê quỹ', note: '(Dùng cho VNĐ)', unit: 'Bộ phận', dated: null, meta: NO, signers: by('Kế toán trưởng', 'Thủ quỹ', 'Người chịu trách nhiệm kiểm kê quỹ'), parts: [...CASH_COUNT('tiền mặt'),
    { key: 'quy', columns: [c('A', 'STT'), c('B', 'Diễn giải'), n('1', 'Số lượng (tờ)'), n('2', 'Số tiền')], blank: [['I', 'Số dư theo sổ quỹ:', 'x'], ['II', 'Số kiểm kê thực tế:', 'x'], ['1', 'Trong đó: - Loại'], ['2', '- Loại'], ['3', '- Loại'], ['4', '- Loại'], ['5', '- …'], ['III', 'Chênh lệch (III = I - II):', 'x']] }, ...CASH_END] },
  { no: '08b-TT', title: 'Bảng kiểm kê quỹ', note: '(Dùng cho ngoại tệ, vàng tiền tệ)', unit: 'Bộ phận', dated: null, meta: NO, signers: by('Thủ quỹ', 'Kế toán trưởng', 'Người chịu trách nhiệm kiểm kê quỹ'), parts: [...CASH_COUNT('ngoại tệ, vàng bạc...'),
    { key: 'quy', columns: [c('A', 'STT'), c('B', 'Diễn giải'), c('C', 'Đơn vị tính'), n('1', 'Số lượng'), n('2', 'Đơn giá'), g('3', 'Tính ra VNĐ', 'Tỷ giá'), g('4', 'Tính ra VNĐ', 'VNĐ'), c('D', 'Ghi chú')],
      blank: [['I', 'Số dư theo sổ quỹ', 'x', 'x'], ['II', 'Số kiểm kê thực tế (*)', 'x', 'x'], ['1', '- Loại'], ['2', '- Loại'], ['3', '- …'], ['III', 'Chênh lệch (III = I - II)', 'x', 'x']] }, ...CASH_END] },
  { no: '09-TT', title: 'Bảng kê chi tiền', unit: 'Bộ phận', dated: day, meta: [], signers: by('Người lập bảng kê', 'Kế toán trưởng', 'Người duyệt'), parts: ['Họ và tên người chi: {nguoi}', 'Bộ phận (hoặc địa chỉ): {bophan}', 'Chi cho công việc: {viec}',
    { key: 'chi', blank: 8, total: [null, 'Cộng'], columns: [c('A', 'STT'), c('B', 'Chứng từ: số hiệu', { group: 'Chứng từ', label: 'Số hiệu' }), c('C', 'Chứng từ: ngày, tháng', { group: 'Chứng từ', label: 'Ngày, tháng' }), c('D', 'Nội dung chi'), n('1', 'Số tiền')] },
    'Số tiền bằng chữ: {bangchu}', '(Kèm theo {kemtheo} chứng từ gốc).'] },

  { no: '01-TSCĐ', title: 'Biên bản giao nhận TSCĐ', unit: 'Bộ phận', dated: day, meta: NC, signers: by('Giám đốc bên nhận!', 'Kế toán trưởng bên nhận', 'Người nhận', 'Người giao'), parts: ['Căn cứ Quyết định số: {qd} ngày {ngayqd:ngay} của {cua} về việc bàn giao TSCĐ', 'Ban giao nhận TSCĐ gồm:',
    '- Ông/Bà: {giao} chức vụ: {cvgiao} Đại diện bên giao', '- Ông/Bà: {nhan} chức vụ: {cvnhan} Đại diện bên nhận', '- Ông/Bà: {khac} chức vụ: {cvkhac} Đại diện: {ddkhac}', 'Địa điểm giao nhận TSCĐ: {diadiem}', 'Xác nhận việc giao nhận TSCĐ như sau:',
    { key: 'taisan', blank: 5, total: [null, 'Cộng', 'x', 'x', 'x', 'x', 'x', null, null, null, null, null, 'x'], columns: [c('A', 'STT'), c('B', 'Tên, ký hiệu quy cách (cấp hạng TSCĐ)'), c('C', 'Số hiệu/Mã TSCĐ'), c('D', 'Nước sản xuất (XD)'), c('1', 'Năm sản xuất'), c('2', 'Năm đưa vào sử dụng'),
      c('3', 'Công suất (diện tích thiết kế)'), ...['Giá mua', 'Chi phí vận chuyển', 'Chi phí chạy thử', '…', 'Nguyên giá TSCĐ'].map((l, i) => g(`${4 + i}`, 'Tính nguyên giá tài sản cố định', l)), c('E', 'Tài liệu kỹ thuật kèm theo', { group: 'Tính nguyên giá tài sản cố định', label: 'Tài liệu kỹ thuật kèm theo' })] },
    { key: 'phutung', title: 'DỤNG CỤ, PHỤ TÙNG KÈM THEO', blank: 4, columns: [c('A', 'Số thứ tự'), c('B', 'Tên, qui cách dụng cụ, phụ tùng'), c('C', 'Đơn vị tính'), n('1', 'Số lượng'), n('2', 'Giá trị')] }] },
  { no: '02-TSCĐ', title: 'Biên bản thanh lý TSCĐ', unit: 'Bộ phận', dated: day, meta: NC, signDate: true, signers: by('Trưởng Ban thanh lý'), parts: ['Căn cứ Quyết định số: {qd} ngày {ngayqd:ngay} của {cua} về việc thanh lý tài sản cố định.', '# I. Ban thanh lý TSCĐ gồm:', ...board('Trưởng ban', ''),
    '# II. Tiến hành thanh lý TSCĐ:', '- Tên, ký mã hiệu, qui cách (cấp hạng) TSCĐ: {ten}', '- Số hiệu TSCĐ/Mã TSCĐ: {ma}', '- Năm sản xuất: {namsx}', '- Năm đưa vào sử dụng: {namsd} Số thẻ TSCĐ: {the}', '- Nguyên giá TSCĐ: {nguyengia}',
    '- Giá trị hao mòn đã trích đến thời điểm thanh lý: {haomon}', '- Giá trị còn lại của TSCĐ: {conlai}', '# III. Kết luận của Ban thanh lý TSCĐ:', '{ketluan}'],
    tail: { parts: ['# IV. Kết quả thanh lý TSCĐ:', '- Chi phí thanh lý TSCĐ: {chiphi} (viết bằng chữ): {chiphichu}', '- Giá trị thu hồi: {thuhoi} (viết bằng chữ): {thuhoichu}', '- Đã ghi giảm sổ TSCĐ ngày {ngaygiam:ngay}'], signers: by('Giám đốc!', 'Kế toán trưởng') } },
  { no: '03-TSCĐ', title: 'Biên bản bàn giao TSCĐ sửa chữa, bảo dưỡng hoặc nâng cấp, cải tạo hoàn thành', unit: 'Bộ phận', dated: day, meta: NC, signers: by('Đại diện đơn vị nhận', 'Đại diện đơn vị giao'), parts: ['Căn cứ Quyết định số: {qd} ngày {ngayqd:ngay} của {cua}', 'Chúng tôi gồm:',
    '- Ông/Bà: {sua} Chức vụ: {cvsua} Đại diện: {ddsua} đơn vị sửa chữa, bảo dưỡng hoặc nâng cấp, cải tạo', '- Ông/Bà: {chu} Chức vụ: {cvchu} Đại diện: {ddchu} đơn vị có TSCĐ.', 'Đã kiểm nhận việc sửa chữa, bảo dưỡng hoặc nâng cấp, cải tạo TSCĐ như sau:',
    '- Tên, ký mã hiệu, quy cách (cấp hạng) TSCĐ: {ten}', '- Số hiệu TSCĐ: {ma} Số thẻ TSCĐ: {the}', '- Bộ phận quản lý, sử dụng: {bophan}', '- Thời gian sửa chữa, bảo dưỡng hoặc nâng cấp, cải tạo từ ngày {tu:ngay} đến ngày {den:ngay}', 'Các bộ phận sửa chữa, bảo dưỡng hoặc nâng cấp, cải tạo gồm có:',
    { key: 'sua', blank: 5, total: [null, 'Cộng'], columns: [c('A', 'Tên bộ phận cần sửa chữa, bảo dưỡng hoặc nâng cấp, cải tạo'), c('B', 'Nội dung (mức độ) công việc sửa chữa, bảo dưỡng hoặc nâng cấp, cải tạo'), n('1', 'Giá dự toán'), n('2', 'Chi phí thực tế'), c('3', 'Kết quả kiểm tra sau sửa chữa, bảo dưỡng hoặc nâng cấp, cải tạo')] },
    'Kết luận: {ketluan}'] },
  { no: '04-TSCĐ', title: 'Biên bản đánh giá lại TSCĐ', unit: 'Bộ phận', dated: day, meta: NC, signDate: true, signers: by('Ủy viên/người lập', 'Kế toán trưởng', 'Chủ tịch Hội đồng'), parts: ['- Căn cứ Quyết định số: {qd} ngày {ngayqd:ngay} của {cua} về việc đánh giá lại TSCĐ', ...board('Chủ tịch Hội đồng'),
    'Đã thực hiện đánh giá lại giá trị các TSCĐ sau đây:', { key: 'danhgia', blank: 5, total: [null, 'Cộng', 'x', 'x'], columns: [c('A', 'STT'), c('B', 'Tên, ký mã hiệu, qui cách (cấp hạng) TSCĐ'), c('C', 'Số hiệu TSCĐ'), c('D', 'Số thẻ TSCĐ'),
      ...['Giá trị đang ghi sổ', 'Giá trị còn lại theo đánh giá lại', 'Chênh lệch'].flatMap((x, i) => ['Nguyên giá', 'Hao mòn', 'Giá trị còn lại'].map((l, k) => g(`${i * 3 + k + 1}`, x, l)))] }, 'Kết luận: {ketluan}'] },
  { no: '05-TSCĐ', title: 'Biên bản tổng hợp kiểm kê tài sản cố định', unit: 'Bộ phận', dated: null, meta: NO, signDate: true, signers: [{ title: 'Giám đốc', note: 'Ghi ý kiến giải quyết số chênh lệch\nKý, họ tên, đóng dấu' }, ...by('Kế toán trưởng', 'Trưởng Ban kiểm kê')],
    parts: ['Thời điểm kiểm kê: {gio} giờ ngày {ngaykk:ngay}', 'Ban kiểm kê gồm:', ...board('Trưởng ban'), 'Đã kiểm kê TSCĐ, kết quả như sau:', { key: 'taisan', blank: 5, total: [null, 'Cộng', null, 'x', 'x', 'x', null, null, 'x', null, null, 'x', null, null, 'x'],
      columns: [c('A', 'Số TT'), c('B', 'Tên TSCĐ'), c('C', 'Đơn vị tính'), c('D', 'Mã số'), c('E', 'Nơi sử dụng'), ...['Theo sổ kế toán', 'Theo kiểm kê', 'Chênh lệch'].flatMap((x, i) => ['Số lượng', 'Nguyên giá', 'Giá trị còn lại'].map((l, k) => g(`${i * 3 + k + 1}`, x, l))), c('F', 'Ghi chú')] }] },
  { no: '06-TSCĐ', title: 'Bảng tính và phân bổ khấu hao TSCĐ', unit: 'Bộ phận', dated: month, meta: NO, signDate: true, signers: by('Người lập bảng', 'Kế toán trưởng'), parts: [{ key: 'khauhao', blank: DEPRECIATION_ROWS.map((r, i) => [`${i + 1}`, r]), total: [null, 'Cộng', 'x'],
    columns: depreciationColumns([...[1, 2, 3, 4].map(() => ({ code: '627', name: 'Phân xưởng (sản phẩm)' })), ...[['623', 'Chi phí sử dụng máy thi công'], ['641', 'Chi phí bán hàng'], ['642', 'Chi phí quản lý doanh nghiệp'], ['241', 'XDCB dở dang'], ['242', 'Chi phí chờ phân bổ'], ['335', 'Chi phí phải trả']].map(([code, name]) => ({ code, name }))]) }] },
]

/** Các mẫu in khổ ngang trong văn bản gốc. */
for (const no of ['01-LĐTL', '02-LĐTL', '03-LĐTL', '04-LĐTL', '07-LĐTL', '08-LĐTL', '05-VT', '05-TSCĐ', '06-TSCĐ']) VOUCHER_FORMS.find(f => f.no === no)!.wide = true

export const voucherForm = (no: string) => VOUCHER_FORMS.find(f => f.no === no)!
/** Loại mẫu in của máy chủ dùng cho một mẫu: phiếu thu, chi và phiếu kho có loại riêng từ trước. */
export const templateKind = (no: string) => (no === '01-TT' || no === '02-TT' ? 'cash' : no === '01-VT' || no === '02-VT' ? 'stock' : no)

export interface FormPiece { text: string; blank?: 'ngắn' | 'dài' | 'ngày'; value?: string }
/** Tách một dòng mẫu thành chữ và chỗ điền. Chỗ trống ở cuối dòng kéo hết dòng. */
export function formLine(line: string, values: Record<string, string | null | undefined>): FormPiece[] {
  const pieces: FormPiece[] = []
  let at = 0
  for (const m of line.matchAll(/\{(\w+)(:ngay)?\}/g)) {
    if (m.index > at) pieces.push({ text: line.slice(at, m.index) })
    const v = values[m[1]]?.trim(), iso = m[2] && v ? /^(\d{4})-(\d{2})-(\d{2})/.exec(v) : null
    at = m.index + m[0].length
    pieces.push(v ? { text: '', value: iso ? `${iso[3]} tháng ${iso[2]} năm ${iso[1]}` : v } : { text: '', blank: m[2] ? 'ngày' : at === line.length ? 'dài' : 'ngắn' })
  }
  if (at < line.length) pieces.push({ text: line.slice(at) })
  return pieces
}

export interface FormFill { /** Ngày lập, hoặc ngày cuối tháng của bảng theo tháng. */ date?: string | null; /** Số, Nợ, Có, Quyển số, Đơn vị tính, Bộ phận. */ head?: Record<string, string | null | undefined>
  values?: Record<string, string | null | undefined>; tables?: Record<string, { rows: Cell[][]; columns?: Column[]; /** Dòng cộng lấy từ máy chủ; không khai thì cộng các cột mà mọi dòng đều có số. */ total?: Cell[] }> }
/** Dòng cộng của một bảng: nhãn và dấu x theo mẫu, cột số chỉ cộng khi mọi dòng đều có số, để tổng không bị hiểu là đủ khi còn dòng chưa có số. */
export function totalRow(t: FormTable, columns: Column[], rows: Cell[][]): Cell[] | null {
  if (!t.total) return null
  return columns.map((col, i) => t.total![i] ?? (col.numeric && rows.length > 0 && rows.every(r => r[i] != null && r[i] !== '') ? addMoney(rows.map(r => r[i]!)) : null))
}
/** Ký hiệu mẫu chỉ in khi năm theo Thông tư 99 và công ty chưa đổi ô ký của mẫu. */
export const formNumber = (no: string, regime: string | null | undefined, ownSigners: boolean) => (regime === 'TT99' && !ownSigners
  ? [`Mẫu số ${no}`, '(Kèm theo Thông tư số 99/2025/TT-BTC ngày 27 tháng 10 năm 2025 của Bộ trưởng Bộ Tài chính)'] : null)
export const formNote = (no: string, regime: string | null | undefined, ownSigners: boolean) => (formNumber(no, regime, ownSigners) ? ''
  : ownSigners && regime === 'TT99' ? `Mẫu của công ty, ô ký khác mẫu ${no} của Thông tư 99/2025/TT-BTC. ` : `Mẫu in nội bộ, trình bày theo mẫu ${no} của Thông tư 99/2025/TT-BTC. `)
