import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { ApiError, get, post, type Account, type Period } from './api'
import { askConfirm } from './ask'
import { AccountSelect, ErrorBox, ExportButton } from './common'
import { useAction } from './hooks'
import { useFresh } from './fresh'
import { formatDate, formatMoney, today } from './money'
import { problemText, readSheetBook, type WorkbookData } from './sheetread'
import { mapSheet, type ImportField, type MappedSheet } from './importmap'
import { loadPart } from './loadpart'
import { navStore } from './nav'
import { ACTION_NEEDS, IMPORT_NEEDS, missingText } from './openingaccess'
import { suggestOpeningDate } from './openingdate'
import { hasPermission, usePermissions } from './perms'

type Field = ImportField
interface Kind { title: string; path: string; fields: Field[]; example: string[][]; help: string }

// Header aliases are matched without diacritics (headerKey). The example rows use placeholder codes, not legal account codes.
const KINDS: Record<string, Kind> = {
  accounts: {
    title: 'Hệ thống tài khoản', path: '/import/accounts',
    help: 'TK cấp trên phải là TK tổng hợp (cột "Chi tiết" = Không). Thứ tự dòng tùy ý — cấp trên được tạo trước. Mã đã có thì bỏ qua, không ghi đè.',
    fields: [
      { key: 'code', label: 'Mã TK', aliases: ['ma tk', 'ma tai khoan', 'so hieu tk', 'so hieu tai khoan', 'tai khoan', 'code'], required: true },
      { key: 'name', label: 'Tên TK', aliases: ['ten tk', 'ten tai khoan', 'ten', 'name'], required: true },
      { key: 'parentCode', label: 'TK cấp trên', aliases: ['tk cap tren', 'tai khoan cap tren', 'tk me', 'parent'] },
      { key: 'isPostable', label: 'Chi tiết', aliases: ['chi tiet', 'tk chi tiet', 'hach toan', 'hach toan truc tiep', 'postable'] },
      { key: 'requiresPartner', label: 'Theo dõi đối tượng', aliases: ['theo doi doi tuong', 'bat buoc doi tuong', 'doi tuong'] },
      { key: 'openItem', label: 'Công nợ', aliases: ['cong no', 'cong no theo chung tu', 'open item'] },
      { key: 'cashKind', label: 'Loại tiền', aliases: ['loai tien', 'tien', 'cash kind'] },
      { key: 'negativePolicy', label: 'Số dư âm', aliases: ['so du am', 'negative'] },
      { key: 'balanceDisplay', label: 'Trình bày số dư', aliases: ['trinh bay so du', 'luong tinh'] },
      { key: 'reportTags', label: 'Nhãn BC', aliases: ['nhan bc', 'nhan bao cao', 'nhan'] },
    ],
    example: [['TIEN', 'Tiền (tổng hợp)', '', 'Không', '', '', '', '', ''], ['TM01', 'Tiền mặt quỹ chính', 'TIEN', 'Có', '', '', 'Tiền mặt', 'Chặn', ''],
      ['PTKH', 'Phải thu khách hàng', '', 'Có', 'Có', 'Phải thu', '', '', 'Lưỡng tính']],
  },
  partners: {
    title: 'Đối tượng (khách hàng, NCC, nhân viên)', path: '/import/partners',
    help: 'Vai trò: KH, NCC, NV, KHAC (nhiều vai trò cách nhau dấu phẩy). Mã đã có thì bỏ qua, không ghi đè.',
    fields: [
      { key: 'code', label: 'Mã đối tượng', aliases: ['ma doi tuong', 'ma', 'ma kh', 'ma ncc', 'ma khach hang', 'ma nha cung cap', 'code'], required: true },
      { key: 'name', label: 'Tên', aliases: ['ten doi tuong', 'ten', 'ten khach hang', 'ten nha cung cap', 'name'], required: true },
      { key: 'roles', label: 'Vai trò', aliases: ['vai tro', 'loai', 'nhom', 'loai doi tuong', 'roles'] },
      { key: 'taxCode', label: 'Mã số thuế', aliases: ['ma so thue', 'mst', 'tax code'] },
    ],
    example: [['KH001', 'Công ty TNHH Ví Dụ', 'KH', ''], ['NCC001', 'Nhà cung cấp Ví Dụ', 'NCC, KH', '']],
  },
  items: {
    title: 'Vật tư, hàng hóa', path: '/import/items',
    help: 'TK kho là TK chi tiết hàng tồn kho (không phải TK tiền/công nợ). Mã đã có thì bỏ qua, không ghi đè.',
    fields: [
      { key: 'code', label: 'Mã vật tư', aliases: ['ma vat tu', 'ma hang', 'ma', 'ma hang hoa', 'code'], required: true },
      { key: 'name', label: 'Tên vật tư', aliases: ['ten vat tu', 'ten hang', 'ten', 'ten hang hoa', 'name'], required: true },
      { key: 'unit', label: 'Đơn vị tính', aliases: ['don vi tinh', 'dvt', 'don vi', 'unit'], required: true },
      { key: 'inventoryAccount', label: 'TK kho', aliases: ['tk kho', 'tai khoan kho', 'tk hang ton kho', 'tai khoan'], required: true },
    ],
    example: [['VT001', 'Vật tư ví dụ', 'cái', 'HTK'], ['VT002', 'Hàng hóa ví dụ', 'kg', 'HTK']],
  },
  groups: {
    title: 'Nhóm danh mục (cây nhóm)', path: '/import/groups',
    help: 'Loại danh mục: Đối tượng, Vật tư, TSCĐ, CCDC, Chi phí trả trước, Kho. Nhóm con ghi mã nhóm cha; thứ tự dòng tùy ý. Mã đã có thì giữ nguyên, không ghi đè.',
    fields: [
      { key: 'domain', label: 'Loại danh mục', aliases: ['loai danh muc', 'loai', 'danh muc'], required: true },
      { key: 'code', label: 'Mã nhóm', aliases: ['ma nhom', 'ma', 'nhom', 'code'], required: true },
      { key: 'name', label: 'Tên nhóm', aliases: ['ten nhom', 'ten', 'name'], required: true },
      { key: 'parentCode', label: 'Mã nhóm cha', aliases: ['ma nhom cha', 'nhom cha', 'thuoc nhom', 'nhom cap tren', 'parent'] },
      { key: 'note', label: 'Ghi chú', aliases: ['ghi chu', 'dien giai', 'note'] },
    ],
    example: [['Vật tư', 'NVL', 'Nguyên vật liệu', '', ''], ['Vật tư', 'NVL-GO', 'Gỗ nguyên liệu', 'NVL', ''], ['TSCĐ', 'MMTB', 'Máy móc, thiết bị', '', ''], ['Đối tượng', 'KH-XK', 'Khách hàng xuất khẩu', '', '']],
  },
  groupMembers: {
    title: 'Xếp mục vào nhóm', path: '/import/group-members',
    help: 'Mỗi dòng là một mục đã có trong danh mục; nhiều nhóm cách nhau dấu phẩy, nhóm phải lập trước. Chỉ thêm vào nhóm, không gỡ khỏi nhóm cũ.',
    fields: [
      { key: 'domain', label: 'Loại danh mục', aliases: ['loai danh muc', 'loai', 'danh muc'], required: true },
      { key: 'code', label: 'Mã', aliases: ['ma', 'ma vat tu', 'ma doi tuong', 'ma tai san', 'ma the', 'ma kho', 'code'], required: true },
      { key: 'groups', label: 'Mã nhóm', aliases: ['ma nhom', 'nhom', 'thuoc nhom', 'groups'], required: true },
    ],
    example: [['Vật tư', 'VT001', 'NVL-GO'], ['Đối tượng', 'KH001', 'KH-XK']],
  },
  stock: {
    title: 'Tồn kho đầu kỳ', path: '/import/opening-stock',
    help: 'Mỗi kho tạo một phiếu nhập kho NHÁP: Nợ TK kho của vật tư / Có TK trung gian chọn bên dưới; ghi sổ phiếu ở màn hình Kho. ' +
      'Chứng từ số dư đầu kỳ (OPB) ghi Nợ đúng TK trung gian này (thay cho các TK hàng tồn kho) để TK trung gian về 0 — tránh tính tồn kho hai lần. ' +
      'Kho phải đã có phương pháp tính giá trước khi ghi sổ. Vật tư theo dõi lô, số sê-ri: mỗi lô một dòng (mỗi số sê-ri một dòng số lượng 1), ghi cột Lô, số sê-ri; vật tư khác để trống.',
    fields: [
      { key: 'warehouse', label: 'Mã kho', aliases: ['ma kho', 'kho', 'warehouse'], required: true },
      { key: 'item', label: 'Mã vật tư', aliases: ['ma vat tu', 'ma hang', 'vat tu', 'item'], required: true },
      { key: 'quantity', label: 'Số lượng', aliases: ['so luong', 'sl', 'luong ton', 'quantity'], required: true, numeric: true },
      { key: 'value', label: 'Giá trị', aliases: ['gia tri', 'thanh tien', 'gia tri ton', 'value'], required: true, numeric: true },
      { key: 'description', label: 'Diễn giải', aliases: ['dien giai', 'ghi chu', 'description'] },
      { key: 'lot', label: 'Lô, số sê-ri', aliases: ['lo', 'ma lo', 'so lo', 'so se ri', 'se ri', 'serial', 'lot'] },
      { key: 'manufacturedDate', label: 'Ngày sản xuất', aliases: ['ngay san xuat', 'nsx'], date: true },
      { key: 'expiryDate', label: 'Hạn dùng', aliases: ['han dung', 'han su dung', 'hsd'], date: true },
    ],
    example: [['KHO1', 'VT001', '100', '5000000', '', '', '', ''], ['KHO1', 'VT002', '12.5', '1250000', '', '', '', ''], ['KHO1', 'THUOC', '30', '900000', '', 'L2401', '01/01/2026', '01/01/2027']],
  },
  assets: {
    title: 'TSCĐ, CCDC, chi phí trả trước đầu kỳ', path: '/import/assets',
    help: 'Làm SAU khi chứng từ số dư đầu kỳ (OPB) đã ghi sổ: nguyên giá từng thẻ được lấy từ dòng Nợ TK tài sản trên chứng từ OPB (không gõ tay vào sổ). ' +
      'TSCĐ: nhập nguyên giá, hao mòn lũy kế, số tháng sử dụng và số tháng CÒN LẠI — khấu hao tiếp từ ngày số dư, không trích bù kỳ cũ. ' +
      'CCDC, chi phí trả trước: nhập giá trị còn lại vào cột Nguyên giá, hao mòn 0, để trống TK hao mòn; cột Loại ghi "TSCĐ", "CCDC" hoặc "Chi phí trả trước". Thẻ tạo ở trạng thái nháp; ghi tăng ở đúng tab của từng loại trong phân hệ Tài sản, CCDC.',
    fields: [
      { key: 'code', label: 'Mã tài sản', aliases: ['ma tai san', 'ma ts', 'ma the', 'ma', 'code'], required: true },
      { key: 'name', label: 'Tên tài sản', aliases: ['ten tai san', 'ten ts', 'ten', 'name'], required: true },
      { key: 'class', label: 'Loại', aliases: ['loai', 'loai tai san', 'phan loai'] },
      { key: 'assetAccount', label: 'TK tài sản', aliases: ['tk tai san', 'tk nguyen gia', 'tai khoan tai san'], required: true },
      { key: 'accumulatedAccount', label: 'TK hao mòn', aliases: ['tk hao mon', 'tai khoan hao mon'] },
      { key: 'expenseAccount', label: 'TK chi phí', aliases: ['tk chi phi', 'tai khoan chi phi'], required: true },
      { key: 'originalCost', label: 'Nguyên giá', aliases: ['nguyen gia', 'gia tri con lai'], required: true, numeric: true },
      { key: 'openingAccumulated', label: 'Hao mòn lũy kế', aliases: ['hao mon luy ke', 'hao mon', 'da khau hao'], numeric: true },
      { key: 'usefulLifeMonths', label: 'Số tháng sử dụng', aliases: ['so thang su dung', 'thoi gian su dung thang', 'so thang khau hao'], required: true, numeric: true },
      { key: 'remainingLifeMonths', label: 'Số tháng còn lại', aliases: ['so thang con lai', 'thang con lai'], required: true, numeric: true },
      { key: 'inServiceDate', label: 'Ngày sử dụng', aliases: ['ngay su dung', 'ngay dua vao su dung', 'ngay bat dau su dung'], required: true, date: true },
      { key: 'proration', label: 'Cách tính tháng', aliases: ['cach tinh thang', 'cach tinh'] },
      { key: 'residualValue', label: 'Giá trị thu hồi', aliases: ['gia tri thu hoi', 'gia tri thanh ly uoc tinh'], numeric: true },
    ],
    example: [['TS001', 'Máy móc ví dụ', 'TSCĐ', 'TKTS', 'TKHM', 'TKCP', '200000000', '80000000', '60', '36', '2023-03-15', 'Tròn tháng', ''],
      ['CC001', 'Dụng cụ ví dụ', 'CCDC', 'TKCCDC', '', 'TKCP', '30000000', '0', '12', '6', '2025-07-01', '', '']],
  },
  opening: {
    title: 'Số dư đầu kỳ', path: '/import/opening-balances',
    help: 'Mỗi dòng ghi một bên Nợ hoặc Có. Công nợ nhập chi tiết theo đối tượng (mỗi hóa đơn còn nợ một dòng, có hạn thanh toán) để theo dõi thanh toán. ' +
      'Ngoại tệ: ghi loại tiền và số nguyên tệ, số tiền quy đổi ở cột Nợ/Có. Kết quả là một chứng từ OPB ở trạng thái Nháp — gửi duyệt và ghi sổ ở màn hình Chứng từ. ' +
      'Số tiền: không dùng dấu phân cách nghìn, hoặc ghi đủ (1.000.000); "1.000" / "1,500" bị từ chối vì không rõ nghĩa.',
    fields: [
      { key: 'accountCode', label: 'Mã TK', aliases: ['ma tk', 'tai khoan', 'tk', 'so hieu tk', 'ma tai khoan'], required: true },
      { key: 'partnerCode', label: 'Mã đối tượng', aliases: ['ma doi tuong', 'doi tuong', 'ma kh', 'ma ncc'] },
      { key: 'debit', label: 'Dư Nợ', aliases: ['du no', 'no', 'so du no', 'debit'], numeric: true },
      { key: 'credit', label: 'Dư Có', aliases: ['du co', 'co', 'so du co', 'credit'], numeric: true },
      { key: 'currency', label: 'Loại tiền', aliases: ['loai tien', 'ma loai tien', 'ma ngoai te', 'currency'] },
      { key: 'foreignAmount', label: 'Số nguyên tệ', aliases: ['so nguyen te', 'nguyen te', 'so tien nguyen te', 'foreign amount'], numeric: true },
      { key: 'dueDate', label: 'Hạn thanh toán', aliases: ['han thanh toan', 'han tt', 'ngay den han', 'due date'], date: true },
      { key: 'description', label: 'Diễn giải', aliases: ['dien giai', 'noi dung', 'ghi chu', 'description'] },
    ],
    example: [['TM01', '', '15000000', '', '', '', '', 'Tồn quỹ'], ['PTKH', 'KH001', '22000000', '', '', '', '2026-02-15', 'HĐ 0000123 còn nợ'],
      ['PTKH', 'KH002', '25350000', '', 'USD', '1000', '', 'HĐ xuất khẩu còn nợ'], ['VON', '', '', '62350000', '', '', '', 'Vốn góp']],
  },
  vouchers: {
    title: 'Chứng từ (chuyển dữ liệu)', path: '/import/vouchers',
    help: 'Các dòng cùng "Mã chứng từ" là một chứng từ (phải cân Nợ/Có, cùng ngày). Mỗi chứng từ thành một chứng từ Nháp loại GJ; ' +
      'số và diễn giải gốc ghi vào diễn giải. Mã chứng từ đã nhập sẽ bị từ chối nếu nhập lại. Sau khi nhập: người lập bấm "Gửi duyệt tất cả", ' +
      'người duyệt (khác người lập) bấm "Duyệt và ghi sổ tất cả". Cột "Loại chứng từ": để trống (chứng từ thường) hoặc CLS cho bút toán kết chuyển xác định kết quả. Cột "Mã bộ phận" (nếu có) gắn dòng vào trung tâm chi phí để báo cáo theo bộ phận.',
    fields: [
      { key: 'key', label: 'Mã chứng từ', aliases: ['ma chung tu', 'stt rec', 'khoa', 'key'], required: true },
      { key: 'date', label: 'Ngày', aliases: ['ngay', 'ngay ct', 'ngay chung tu', 'ngay hach toan', 'date'], required: true, date: true },
      { key: 'number', label: 'Số chứng từ gốc', aliases: ['so chung tu goc', 'so ct', 'so chung tu', 'number'] },
      { key: 'description', label: 'Diễn giải', aliases: ['dien giai', 'noi dung', 'description'] },
      { key: 'accountCode', label: 'Mã TK', aliases: ['ma tk', 'tai khoan', 'tk', 'so hieu tk'], required: true },
      { key: 'partnerCode', label: 'Mã đối tượng', aliases: ['ma doi tuong', 'doi tuong', 'ma kh', 'ma ncc'] },
      { key: 'debit', label: 'Nợ', aliases: ['no', 'ps no', 'phat sinh no', 'debit'], numeric: true },
      { key: 'credit', label: 'Có', aliases: ['co', 'ps co', 'phat sinh co', 'credit'], numeric: true },
      { key: 'currency', label: 'Loại tiền', aliases: ['loai tien', 'ma nt', 'currency'] },
      { key: 'foreignAmount', label: 'Số nguyên tệ', aliases: ['so nguyen te', 'nguyen te', 'foreign amount'], numeric: true },
      { key: 'lineDescription', label: 'Diễn giải dòng', aliases: ['dien giai dong', 'ghi chu dong'] },
      { key: 'type', label: 'Loại chứng từ', aliases: ['loai chung tu', 'loai ct', 'type'] },
      { key: 'costCenterCode', label: 'Mã bộ phận', aliases: ['ma bo phan', 'bo phan', 'ma bp', 'trung tam chi phi', 'cost center'] },
    ],
    example: [['CT001', '2026-01-05', 'PC 12', 'Chi tạm ứng', 'TU', 'NV01', '5000000', '', '', '', ''],
      ['CT001', '2026-01-05', 'PC 12', 'Chi tạm ứng', 'TM01', '', '', '5000000', '', '', '']],
  },
}

interface Batch { id: string; createdAt: string; createdBy: string; fileName?: string | null; sheetName?: string | null; voucherCount: number; from?: string | null; to?: string | null; total: string; statuses: Record<string, number>
  status?: 'Committed' | 'Failed'; lineCount?: number; fileTotal?: string; issueCount?: number }
interface BatchVoucher { id: string; number: string; postingDate: string; amount: string; status: string; sourceKey: string | null; sourceLine: number | null; lineCount: number | null }
interface BatchDetail { batch: Batch; vouchers: BatchVoucher[]; issues: Issue[] }
const ISSUE_COLUMNS = [{ header: 'Dòng' }, { header: 'Cột' }, { header: 'Lỗi', width: 70 }]
const issueRows = (list: Issue[]) => list.map(i => [i.line ? String(i.line) : '', i.field, i.message])

/**
 * Lịch sử lô nhập chứng từ: mỗi lần bấm nhập là một lô, kể cả lần bị từ chối vì lỗi (không tạo gì, giữ danh sách lỗi để tải về).
 * Mở lô để xem từng chứng từ với trạng thái hiện tại và dòng nguồn trong tệp. Chỉ đọc: chứng từ đã ghi sổ không xóa ở đây, sửa bằng chứng từ đảo ở màn Chứng từ.
 */
function ImportBatchHistory({ reload }: { reload: string }) {
  const [batches, setBatches] = useState<Batch[]>([])
  const [open, setOpen] = useState<BatchDetail | null>(null)
  const { busy, error, run } = useAction()
  const load = useCallback(() => run(async () => setBatches(await get<Batch[]>('/import/vouchers/batches'))), [run])
  useEffect(() => { load() }, [load, reload])
  const show = (id: string) => run(async () => setOpen(await get<BatchDetail>(`/import/vouchers/batches/${id}`)))
  const failed = (b: Batch) => b.status === 'Failed'
  return <section className="panel" data-section="import-history">
    <div className="toolbar"><h3>Lịch sử lô nhập chứng từ</h3><button disabled={busy} onClick={load}>Tải lại</button></div>
    <ErrorBox error={error} />
    <div className="scroll" style={{ maxHeight: 320 }}><table className="grid" aria-label="Lịch sử lô nhập">
      <thead><tr><th>Thời gian</th><th>Người nhập</th><th>Tệp</th><th className="num">Số dòng</th><th className="num">Chứng từ</th><th className="num">Tổng Nợ của tệp</th><th>Kết quả</th><th /></tr></thead>
      <tbody>{batches.map(b => <tr key={b.id}><td>{new Date(b.createdAt).toLocaleString('vi-VN')}</td><td>{b.createdBy}</td><td>{b.fileName ?? 'không rõ tệp'}{b.sheetName ? ` (${b.sheetName})` : ''}</td>
        <td className="num">{b.lineCount || ''}</td><td className="num">{b.voucherCount}</td><td className="num">{formatMoney(b.fileTotal && b.fileTotal !== '0' ? b.fileTotal : b.total)}</td>
        <td>{failed(b) ? <span style={{ color: 'var(--danger)' }}>Lỗi, không tạo gì ({b.issueCount} lỗi)</span> : statusText(b.statuses)}</td>
        <td><button disabled={busy} onClick={() => show(b.id)}>{failed(b) ? 'Xem lỗi' : 'Xem chứng từ'}</button></td></tr>)}
        {!busy && batches.length === 0 && <tr><td colSpan={8} className="muted">Chưa có lô nhập nào.</td></tr>}</tbody></table></div>
    {open && <div className="panel" aria-label="Chi tiết lô nhập">
      <div className="toolbar"><b>Lô {new Date(open.batch.createdAt).toLocaleString('vi-VN')} · {open.batch.fileName ?? 'không rõ tệp'}</b><button onClick={() => setOpen(null)}>Đóng</button></div>
      {open.issues.length > 0 && <>
        <p>Lần nhập này bị từ chối, không tạo chứng từ nào. Sửa đúng các dòng dưới đây trong tệp rồi nhập lại; chứng từ đã nhập ở lô khác sẽ bị báo trùng mã, không tạo thêm.</p>
        <div className="scroll" style={{ maxHeight: 280 }}><table className="grid"><thead><tr><th>Dòng</th><th>Cột</th><th>Lỗi</th></tr></thead>
          <tbody>{open.issues.map((i, n) => <tr key={n}><td>{i.line || '—'}</td><td>{i.field}</td><td>{i.message}</td></tr>)}</tbody></table></div>
        <ExportButton fileName="loi-nhap-chung-tu" sheet="Lỗi" title="Lỗi nhập chứng từ" columns={ISSUE_COLUMNS} rows={issueRows(open.issues)} />
      </>}
      {open.vouchers.length > 0 && <div className="scroll" style={{ maxHeight: 320 }}><table className="grid"><thead><tr><th>Dòng trong tệp</th><th>Mã trong tệp</th><th>Số chứng từ</th><th>Ngày</th><th className="num">Tổng Nợ</th><th>Trạng thái</th></tr></thead>
        <tbody>{open.vouchers.map(v => <tr key={v.id}><td>{v.sourceLine ?? ''}{v.lineCount ? ` (${v.lineCount} dòng)` : ''}</td><td>{v.sourceKey}</td>
          <td><button className="link" onClick={() => navStore.go?.('vouchers', undefined, { open: { type: 'voucher', id: v.id } })}>{v.number}</button></td>
          <td>{formatDate(v.postingDate)}</td><td className="num">{formatMoney(v.amount)}</td><td>{STATUS_VI[v.status] ?? v.status}</td></tr>)}</tbody></table></div>}
    </div>}
  </section>
}
interface ScopePreview { action: string; count: number; from?: string | null; to?: string | null; total: string; statuses: Record<string, number>; vouchers: { id: string; number: string; postingDate: string; amount: string; status: string }[]; fingerprint: string }
interface PostItem { number: string; postingDate: string; amount: string; outcome: string; message?: string | null }
const STATUS_VI: Record<string, string> = { Draft: 'Nháp', Submitted: 'Chờ duyệt', Approved: 'Đã duyệt, chưa ghi sổ', Posted: 'Đã ghi sổ', Rejected: 'Bị trả lại', Cancelled: 'Đã hủy', Reversed: 'Đã đảo' }
const OUTCOME_VI: Record<string, string> = { submitted: 'Đã gửi duyệt', posted: 'Đã ghi sổ', approved_not_posted: 'Đã duyệt, ghi sổ lỗi (chạy lại sẽ chỉ ghi sổ)', approve_failed: 'Duyệt lỗi, chưa đổi trạng thái', submit_failed: 'Gửi duyệt lỗi', changed: 'Đã khác lúc xem trước, bỏ qua' }
const statusText = (s: Record<string, number>) => Object.entries(s).map(([k, n]) => `${STATUS_VI[k] ?? k} ${n}`).join(', ') || 'không còn chứng từ'

/** Gửi duyệt, duyệt và ghi sổ hàng loạt theo lô nhập: mặc định lô vừa chọn, toàn công ty phải chọn rõ; xem trước phạm vi rồi mới chạy, máy chủ kiểm lại đúng phạm vi đã xem. */
function ImportedVoucherActions({ latest }: { latest?: string | null }) {
  const [batches, setBatches] = useState<Batch[]>([])
  const [batch, setBatch] = useState('')
  const [all, setAll] = useState(false)
  const [preview, setPreview] = useState<ScopePreview | null>(null)
  const [items, setItems] = useState<{ label: string; list: PostItem[] } | null>(null)
  const { busy, error, run } = useAction()
  const load = useCallback(() => run(async () => { const list = await get<Batch[]>('/import/vouchers/batches'); setBatches(list); setBatch(b => (latest && list.some(x => x.id === latest) ? latest : b || list[0]?.id || '')) }), [run, latest])
  useEffect(() => { load() }, [load])
  const scope = { batchId: all ? null : batch || null, all }
  const look = (action: 'submit' | 'approve-post') => run(async () => { setItems(null); setPreview(await post<ScopePreview>(`/import/vouchers/preview?action=${action === 'submit' ? 'submit' : 'approve'}`, scope)) })
  const act = () => preview && run(async () => {
    const path = preview.action === 'Submit' ? '/import/vouchers/submit' : '/import/vouchers/approve-post'
    const r = await post<{ done: number; failures: string[]; items?: PostItem[] }>(path, { ...scope, fingerprint: preview.fingerprint })
    setItems({ label: preview.action === 'Submit' ? 'Gửi duyệt' : 'Duyệt và ghi sổ', list: r.items ?? [] }); setPreview(null); load()
  })
  const chosen = batches.find(b => b.id === batch)
  const bad = items?.list.filter(i => i.outcome !== 'posted' && i.outcome !== 'submitted') ?? []
  // Gửi duyệt cần voucher.submit; duyệt và ghi sổ hàng loạt cần cả voucher.approve và voucher.post (máy chủ kiểm từng bước). Được nhập không có nghĩa được ghi sổ.
  usePermissions()
  const noSubmit = missingText(ACTION_NEEDS.submit, hasPermission), noPost = missingText(ACTION_NEEDS.approvePost, hasPermission)
  return <section className="panel">
    <h3>Gửi duyệt, duyệt và ghi sổ chứng từ đã nhập</h3>
    <ErrorBox error={error} />
    <div className="form-row">
      <label>Lô nhập <select aria-label="Lô nhập" value={batch} disabled={all} onChange={e => { setBatch(e.target.value); setPreview(null) }}>
        {batches.length === 0 && <option value="">Chưa có lô nhập nào</option>}
        {batches.map(b => <option key={b.id} value={b.id}>{new Date(b.createdAt).toLocaleString('vi-VN')} · {b.createdBy} · {b.fileName ?? 'không rõ tệp'}{b.sheetName ? ` (${b.sheetName})` : ''} · {b.voucherCount} chứng từ</option>)}</select></label>
      <label><input type="checkbox" checked={all} onChange={e => { setAll(e.target.checked); setPreview(null) }} /> Toàn bộ chứng từ nhập của công ty (mọi lô)</label>
    </div>
    {chosen && !all && <p className="muted">Lô này: {chosen.from ? `ngày ${formatDate(chosen.from)} đến ${formatDate(chosen.to!)}` : ''} · tổng {formatMoney(chosen.total)} · {statusText(chosen.statuses)}.</p>}
    <div className="toolbar">
      <button disabled={busy || (!batch && !all) || !!noSubmit} title={noSubmit} onClick={() => look('submit')}>Xem trước gửi duyệt (người lập)</button>
      <button disabled={busy || (!batch && !all) || !!noPost} title={noPost} onClick={() => look('approve-post')}>Xem trước duyệt và ghi sổ (người duyệt)</button>
    </div>
    {(noSubmit || noPost) && <p className="muted">{noSubmit && `Gửi duyệt: ${noSubmit}`} {noPost && `Duyệt và ghi sổ: ${noPost}`}</p>}
    {preview && <div className="msg" role="status">
      <b>{preview.action === 'Submit' ? 'Gửi duyệt' : 'Duyệt và ghi sổ'} {preview.count} chứng từ</b> {all ? 'của toàn công ty' : 'của lô đã chọn'}
      {preview.count > 0 && <>: ngày {formatDate(preview.from!)} đến {formatDate(preview.to!)}, tổng {formatMoney(preview.total)}, {statusText(preview.statuses)}.</>}
      {preview.statuses.Approved ? <p>{preview.statuses.Approved} chứng từ đã duyệt từ lần trước mà chưa ghi sổ: lần này chỉ ghi sổ, không duyệt lại.</p> : null}
      <div className="toolbar"><button className="primary" disabled={busy || preview.count === 0} onClick={act}>{preview.action === 'Submit' ? `Gửi duyệt ${preview.count} chứng từ` : `Duyệt và ghi sổ ${preview.count} chứng từ`}</button><button onClick={() => setPreview(null)}>Bỏ</button></div>
    </div>}
    {items && <>
      <div className={bad.length ? 'msg error' : 'msg ok'} role="status">{items.label}: {items.list.length - bad.length} chứng từ xong{bad.length ? `, ${bad.length} chứng từ chưa xong (danh sách bên dưới; sửa rồi xem trước và chạy lại, phần đã xong không bị làm lại)` : ''}.</div>
      {items.list.length > 0 && <><div className="scroll" style={{ maxHeight: 320 }}><table className="grid" aria-label="Kết quả từng chứng từ"><thead><tr><th>Số</th><th>Ngày</th><th className="num">Số tiền</th><th>Kết quả</th><th>Lý do</th></tr></thead>
        <tbody>{[...bad, ...items.list.filter(i => !bad.includes(i))].map(i => <tr key={i.number}><td>{i.number}</td><td>{formatDate(i.postingDate)}</td><td className="num">{formatMoney(i.amount)}</td><td>{OUTCOME_VI[i.outcome] ?? i.outcome}</td><td>{i.message ?? ''}</td></tr>)}</tbody></table></div>
        <ExportButton fileName="ket-qua-chung-tu-nhap" sheet="Kết quả" title={`${items.label} chứng từ nhập`} columns={[{ header: 'Số' }, { header: 'Ngày' }, { header: 'Số tiền', numeric: true }, { header: 'Kết quả' }, { header: 'Lý do' }]}
          rows={items.list.map(i => [i.number, formatDate(i.postingDate), i.amount, OUTCOME_VI[i.outcome] ?? i.outcome, i.message ?? ''])} /></>}
    </>}
    <p className="muted">Ghi sổ theo thứ tự ngày, mỗi chứng từ riêng một lần ghi; chứng từ lỗi (kỳ đã khóa, số dư âm bị chặn…) được liệt kê đủ, các chứng từ khác vẫn tiếp tục.</p>
  </section>
}

interface Issue { line: number; field: string; message: string }
interface Result { batchId?: string | null; committed: boolean; valid: number; skipped: number; issues: Issue[]; notes: string[]; voucherNumber?: string | null; totalDebit?: string; totalCredit?: string; documents?: string[] | null; suspects?: string[] | null }

/** Đợt chuyển số đầu kỳ (phần cần cho màn nhập). */
export interface OpeningBatchLite { id: string; code: string; version: number; cutoff: string; status: string; noOpening: boolean; clearingAccountCode: string | null }

interface OpeningVoucher { number: string; postingDate: string; description: string; debits: { accountCode: string; amount: string; remaining: string }[] }

const accountsProblem = (e: unknown) => e instanceof ApiError && e.status === 403
  ? 'Bạn không có quyền xem danh mục tài khoản nên chưa chọn được TK trung gian. Nhờ người có quyền xem chứng từ hoặc báo cáo nhập phần này.'
  : `Chưa tải được danh mục tài khoản${e instanceof Error ? ` (${e.message})` : ''}.`

/** Nhập danh mục và số dư đầu kỳ từ Excel/CSV: đọc tệp → kiểm tra (không ghi) → nhập (tất cả hoặc không gì cả). */
export function ImportData({ initialKind = 'accounts' }: { initialKind?: string }) {
  const [kind, setKind] = useState<keyof typeof KINDS>(initialKind in KINDS ? initialKind : 'accounts')
  const [fileName, setFileName] = useState('')
  // Tệp đã đọc (mọi trang) hoặc danh mục đề xuất; trang và cột người dùng chọn. Bảng đã ánh xạ tính lại mỗi khi đổi trang, đổi cột.
  const [source, setSource] = useState<{ id: number; kind: 'xlsx' | 'csv'; book: WorkbookData } | { id: number; kind: 'preset'; sheet: MappedSheet } | null>(null)
  const [sheetNo, setSheetNo] = useState(0)
  const [picks, setPicks] = useState<Record<string, number>>({})
  const readSeq = useRef(0)   // chỉ nhận tệp được chọn sau cùng
  // Ngày số dư gợi ý: ngày đầu năm tài chính chứa hôm nay (niên độ lệch, năm mở giữa chừng đều đúng); chưa có năm thì để trống cho người dùng chọn, không tự ép 01/01.
  const [date, setDate] = useState('')
  const [dateHint, setDateHint] = useState('')
  const [description, setDescription] = useState('')
  const [counter, setCounter] = useState('')
  const [opb, setOpb] = useState('')
  // Đợt chuyển số đầu kỳ (rà soát đợt 23): chọn đợt thì ngày số dư theo ngày cắt, TK trung gian theo đợt; gửi lại đúng cùng nội dung chỉ trả kết quả đã có.
  const [batchId, setBatchId] = useState('')
  const [reason, setReason] = useState('')
  const [batches, setBatches] = useState<OpeningBatchLite[] | null>(null)
  const [accounts, setAccounts] = useState<Account[] | null>(null)
  const [accountsError, setAccountsError] = useState<unknown>(null)
  const { busy, error, run } = useAction()
  // Danh mục tài khoản cho ô TK trung gian: tách lỗi tải, thiếu quyền và danh mục trống thay vì im lặng để ô chọn trống (rà soát đợt 23).
  useEffect(() => { if (kind === 'stock' && accounts === null && accountsError === null) get<Account[]>('/accounts').then(setAccounts, setAccountsError) }, [kind, accounts, accountsError])
  useEffect(() => {
    if (kind !== 'opening' && kind !== 'stock') return
    let live = true
    get<Period[]>('/periods').then(periods => {
      if (!live) return
      const pick = suggestOpeningDate(periods, today())
      setDate(d => d || pick.date); setDateHint(pick.hint)
    }, () => { if (live) setDateHint('Chưa đọc được danh sách năm tài chính: chọn ngày số dư theo ngày cắt dữ liệu.') })
    return () => { live = false }
  }, [kind])
  const [openings, setOpenings] = useState<OpeningVoucher[] | null>(null)
  useEffect(() => { if (kind === 'assets') run(async () => setOpenings(await get<OpeningVoucher[]>('/import/opening-vouchers'))) }, [kind, run])
  const dated = kind === 'opening' || kind === 'stock'
  useEffect(() => { if (dated && batches === null) run(async () => setBatches((await get<OpeningBatchLite[]>('/opening-batches')).filter(b => !b.noOpening))) }, [dated, batches, run])
  const batch = batches?.find(b => b.id === batchId)
  const pickBatch = (id: string) => {
    setBatchId(id)
    const b = batches?.find(x => x.id === id)
    if (b) { setDate(b.cutoff); if (kind === 'stock' && b.clearingAccountCode) setCounter(b.clearingAccountCode) }
  }
  // Mỗi loại dữ liệu nhập theo đúng quyền máy chủ đòi (rà soát đợt 23); thiếu quyền thì khóa nút và nói rõ, không để kiểm tra rồi bị từ chối.
  usePermissions()
  const denied = missingText(IMPORT_NEEDS[kind], hasPermission)
  const k = KINDS[kind]
  const reset = () => { readSeq.current++; setSource(null); setFileName(''); setSheetNo(0); setPicks({}) }
  const sheet = useMemo(() => {
    if (!source) return null
    if (source.kind === 'preset') return source.sheet
    const s = source.book.sheets[sheetNo]
    const m = mapSheet(s.rows, k.fields, { picks, serial: source.kind === 'xlsx', date1904: source.book.date1904 })
    if (!m) return { error: `Không tìm thấy dòng tiêu đề${source.book.sheets.length > 1 ? ` ở trang "${s.name}"` : ''} (cần ít nhất 2 cột trùng tên với tệp mẫu trong 10 dòng đầu).` }
    const formula = problemText(s)
    return formula ? { ...m, problems: [{ line: 0, field: '', message: formula }, ...m.problems] } : m
  }, [source, sheetNo, picks, k.fields])
  const mapped = sheet && !('error' in sheet) ? sheet : null
  const control = { batchId: batchId || null, reason: reason.trim() || null }
  const payload = !mapped ? null : kind === 'opening' ? { date, description: description || null, rows: mapped.rows, ...control }
    : kind === 'stock' ? { date, counterAccountCode: counter, description: description || null, rows: mapped.rows, ...control }
    : kind === 'assets' ? { openingVoucherNumber: opb, rows: mapped.rows }
    : kind === 'vouchers' ? { rows: mapped.rows, fileName: fileName || null, sheetName: source?.kind === 'xlsx' ? source.book.sheets[sheetNo]?.name ?? null : null }
    : { rows: mapped.rows }
  // Kết quả kiểm tra gắn với toàn bộ nội dung sẽ gửi (loại, tệp, trang, cột đã chọn, ngày, tài khoản, diễn giải, số OPB): đổi bất kỳ phần nào thì phải kiểm tra lại.
  const checkKey = JSON.stringify([kind, source?.id, sheetNo, picks, date, description, counter, opb, batchId, reason.trim()])
  const { value: result, ready, load, clear } = useFresh<Result>(checkKey)

  const send = (commit: boolean) => run(async () => {
    if (!payload) return
    if (commit && kind !== 'opening' && kind !== 'stock' && result?.suspects?.length && !await askConfirm('Có chứng từ nghi nhập trùng', `${result.suspects.length} điểm cần xem ở danh sách bên dưới. Nếu là cùng một nghiệp vụ thì bỏ khỏi tệp rồi nhập lại. Hai khoản khác nhau thì vẫn nhập được.`, 'Vẫn nhập')) return
    await load(() => post<Result>(k.path, { ...payload, commit }))
  })

  return (
    <>
      <ErrorBox error={error} />
      <section className="panel">
        <div className="form-row">
          <label>Loại dữ liệu <select value={kind} onChange={e => { setKind(e.target.value as keyof typeof KINDS); reset() }}>
            {Object.entries(KINDS).map(([key, v]) => { const why = missingText(IMPORT_NEEDS[key], hasPermission); return <option key={key} value={key}>{v.title}{why ? ' (thiếu quyền)' : ''}</option> })}</select></label>
          <button onClick={() => run(async () => { const { downloadXlsx } = await loadPart(import('./xlsx')); downloadXlsx(`mau-nhap-${kind}`, k.title, k.fields.map(f => ({ header: f.label, numeric: f.numeric })), k.example) })}>Tải tệp mẫu (.xlsx)</button>
          {kind === 'accounts' && <button disabled={busy} title="Chỉ điền bảng bên dưới để kiểm tra; chưa ghi gì" onClick={() => {
            reset(); clear()
            const mine = readSeq.current
            run(async () => {
              const { years } = await get<{ years: { regime: string }[] }>('/regime-changes/options')
              if (!years[0]) throw new Error('Mở năm tài chính trước để biết công ty theo chế độ nào.')
              const chart = await get<Record<string, string | number | null>[]>(`/regime-changes/chart?regime=${encodeURIComponent(years[0].regime)}`)
              if (mine !== readSeq.current) return
              if (chart.length === 0) throw new Error(`Phần mềm chưa kèm danh mục tài khoản cho chế độ ${years[0].regime}; nhập từ tệp.`)
              setFileName(`Danh mục đề xuất theo ${years[0].regime}`)
              setSource({ id: mine, kind: 'preset', sheet: { map: Object.fromEntries(k.fields.map((f, i) => [f.key, i])), rows: chart, source: [], missing: [], unknown: [], conflicts: [], problems: [], headerLine: 0, total: chart.length, blank: 0 } })
            })
          }}>Lấy danh mục đề xuất của chế độ</button>}
          <label>Tệp dữ liệu (.xlsx, .csv) <input type="file" accept=".xlsx,.csv,.txt" onChange={e => {
            const f = e.target.files?.[0]
            e.target.value = ''
            if (!f) return
            reset(); clear()
            const mine = readSeq.current
            run(async () => {
              const read = await readSheetBook(f).catch((e: unknown) => { if (mine === readSeq.current) throw e; return null })
              if (!read || mine !== readSeq.current) return   // đã chọn tệp hoặc loại dữ liệu khác trong lúc đọc
              setFileName(f.name); setSheetNo(read.book.active); setSource({ id: mine, ...read })
            })
          }} /></label>
        </div>
        {denied && <div className="msg error" role="status">{k.title}: {denied} Vẫn đọc tệp, xem bảng được; kiểm tra và nhập do người có quyền này làm.</div>}
        <p className="muted">{k.help}</p>
        {kind === 'stock' && accountsError !== null && <div className="msg error" role="alert">{accountsProblem(accountsError)} <button onClick={() => setAccountsError(null)}>Tải lại</button></div>}
        {kind === 'stock' && accounts?.length === 0 && <div className="msg error" role="status">Công ty chưa có tài khoản nào: nhập hệ thống tài khoản trước khi nhập tồn kho.</div>}
        {dated && dateHint && <p className="muted">{dateHint}</p>}
        {dated && <div className="form-row">
          <label>Đợt chuyển số <select aria-label="Đợt chuyển số" value={batchId} onChange={e => pickBatch(e.target.value)}>
            <option value="">— không chọn đợt —</option>
            {(batches ?? []).map(b => <option key={b.id} value={b.id} disabled={b.status !== 'Draft'}>{b.code} · ngày cắt {formatDate(b.cutoff)} · phiên bản {b.version}{b.status !== 'Draft' ? ' (đã kiểm, mở lại để nhập bổ sung)' : ''}</option>)}</select></label>
          <label>Ngày số dư (ngày ghi sổ) <input type="date" value={date} disabled={!!batch} onChange={e => setDate(e.target.value)} /></label>
          {kind === 'stock' && <label>TK trung gian (Có) <AccountSelect accounts={accounts ?? []} filter={a => !a.requiresPartner} value={accounts?.find(a => a.code === counter)?.id ?? ''} onChange={id => setCounter(accounts?.find(a => a.id === id)?.code ?? '')} /></label>}
          <label style={{ flex: 1 }}>Diễn giải chứng từ <input value={description} onChange={e => setDescription(e.target.value)} placeholder={kind === 'stock' ? 'Tồn kho đầu kỳ' : 'Số dư đầu kỳ chuyển sang'} /></label>
        </div>}
        {kind === 'assets' && <div className="form-row">
          <label>Chứng từ số dư đầu kỳ (OPB) đã ghi sổ <select value={opb} onChange={e => setOpb(e.target.value)}><option value="">— chọn —</option>
            {(openings ?? []).map(o => <option key={o.number} value={o.number}>{o.number} · {formatDate(o.postingDate)} · {o.description}</option>)}</select></label>
          {openings?.length === 0 && <span className="muted">Chưa có chứng từ số dư đầu kỳ nào đã ghi sổ. Nhập và ghi sổ số dư tài khoản trước.</span>}
          {(() => { const o = openings?.find(x => x.number === opb); return o && <span className="muted">Phần dư Nợ chưa gán cho thẻ nào: {o.debits.map(d => `${d.accountCode}: còn ${formatMoney(d.remaining)} / ${formatMoney(d.amount)}`).join(' · ')}</span> })()}
        </div>}
      </section>

      {source && <section className="panel">
        {source.kind !== 'preset' && source.book.sheets.length > 1 && <div className="form-row">
          <label>Trang tính <select aria-label="Trang tính" value={sheetNo} onChange={e => { setSheetNo(Number(e.target.value)); setPicks({}) }}>
            {source.book.sheets.map((s, i) => <option key={i} value={i}>{i + 1}. {s.name}{s.hidden ? ' (đang ẩn)' : ''} · {s.size.rows} dòng × {s.size.cols} cột{i === source.book.active ? ' · trang đang mở khi lưu' : ''}</option>)}</select></label>
          <span className="muted">Tệp có {source.book.sheets.length} trang; đang đọc trang “{source.book.sheets[sheetNo].name}”.</span>
        </div>}
        {sheet && 'error' in sheet && <div className="msg error">{sheet.error}</div>}
      </section>}

      {mapped && <section className="panel">
        <h3>{fileName}{source?.kind === 'xlsx' && source.book.sheets.length > 1 ? ` · trang “${source.book.sheets[sheetNo].name}”` : ''}: {mapped.rows.length} dòng dữ liệu</h3>
        {mapped.headerLine > 0 && <p className="muted">Dòng tiêu đề là dòng {mapped.headerLine}; sau tiêu đề có {mapped.total} dòng, nhận {mapped.rows.length} dòng{mapped.blank ? `, bỏ qua ${mapped.blank} dòng trống` : ''}.{source?.kind === 'xlsx' && source.book.date1904 ? ' Tệp dùng hệ ngày 1904; ngày đã đổi theo hệ này.' : ''}</p>}
        <p>Cột nhận ra: {k.fields.filter(f => mapped.map[f.key] !== undefined).map(f => f.label).join(', ')}
          {mapped.unknown.length > 0 && <> · <span className="muted">bỏ qua cột: {mapped.unknown.join(', ')}</span></>}</p>
        {mapped.conflicts.map(c => <div className="form-row" key={c.key}><label>Có {c.columns.length} cột cho “{c.label}” khác số liệu, dùng cột
          <select aria-label={`Chọn cột ${c.label}`} value={picks[c.key] ?? ''} onChange={e => setPicks(p => ({ ...p, [c.key]: Number(e.target.value) }))}>
            <option value="">— chọn —</option>{c.columns.map(x => <option key={x.index} value={x.index}>cột thứ {x.index + 1} ({x.header})</option>)}</select></label></div>)}
        {mapped.missing.length > 0 && <div className="msg error">Thiếu cột bắt buộc: {mapped.missing.join(', ')}</div>}
        {mapped.problems.length > 0 && <div className="msg error" role="status"><b>{mapped.problems.length} chỗ cần sửa trước khi kiểm tra</b> (chưa gửi gì lên máy chủ):
          <ul>{mapped.problems.slice(0, 50).map((p, i) => <li key={i}>{p.line ? `Dòng ${p.line}` : 'Tệp'}{p.field ? `, ${p.field}` : ''}: {p.message}</li>)}</ul>{mapped.problems.length > 50 && <p>Còn {mapped.problems.length - 50} chỗ nữa.</p>}</div>}
        <div className="scroll" style={{ maxHeight: 260 }}><table className="grid">
          <thead><tr><th>Dòng</th>{k.fields.map(f => <th key={f.key}>{f.label}</th>)}</tr></thead>
          <tbody>{mapped.rows.slice(0, 200).map((r, i) => <tr key={String(r.line)}><td>{r.line}</td>
            {k.fields.map(f => { const v = r[f.key], raw = mapped.source[i]?.[f.key]
              return <td key={f.key} className={f.numeric ? 'num' : undefined}>{f.date && typeof v === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(v) ? formatDate(v) : v ?? ''}{raw && <div className="muted">ô gốc: {raw}</div>}</td> })}</tr>)}</tbody></table></div>
        {mapped.rows.length > 200 && <p className="muted">(hiển thị 200 dòng đầu)</p>}
        <div className="toolbar">
          <button disabled={busy || mapped.missing.length > 0 || mapped.problems.length > 0 || mapped.conflicts.length > 0 || mapped.rows.length === 0 || (kind === 'stock' && !counter) || (kind === 'assets' && !opb) || (dated && !date) || !!denied} title={denied} onClick={() => send(false)}>Kiểm tra</button>
          <button className="primary" disabled={busy || !ready || !result || result.committed || result.issues.length > 0 || !!denied} onClick={() => send(true)}
            title="Chỉ nhập khi lần kiểm tra không còn lỗi">{kind === 'vouchers' ? 'Tạo chứng từ (Nháp)' : kind === 'opening' ? 'Tạo chứng từ số dư (Nháp)' : kind === 'stock' ? 'Tạo phiếu nhập kho (Nháp)' : kind === 'assets' ? 'Tạo thẻ tài sản (Nháp)' : 'Nhập'}</button>
        </div>
      </section>}

      {result && <section className="panel">
        {result.committed
          ? <div className="msg ok">{kind === 'vouchers'
            ? `Đã tạo ${result.valid} chứng từ nháp${result.documents?.length ? ` (${result.documents[0]} … ${result.documents[result.documents.length - 1]})` : ''}.`
            : kind === 'stock'
            ? `Đã tạo phiếu nhập kho nháp ${result.voucherNumber} (${result.valid} dòng). Ghi sổ ở màn hình Kho.`
            : kind === 'opening'
            ? `Đã tạo chứng từ ${result.voucherNumber} (Nháp, ${result.valid} dòng). Vào màn hình Chứng từ để gửi duyệt và ghi sổ.`
            : `Đã nhập ${result.valid} dòng${result.skipped ? `, bỏ qua ${result.skipped} mã đã có` : ''}.`}</div>
          : result.issues.length === 0
            ? <div className="msg ok">Hợp lệ: {result.valid} dòng sẽ được nhập{result.skipped ? `, ${result.skipped} mã đã có sẽ bỏ qua` : ''}. Bấm nút nhập để ghi.</div>
            : <div className="msg error">{result.issues.length} lỗi — chưa ghi gì. Sửa tệp rồi chọn lại.</div>}
        {(kind === 'opening' || kind === 'vouchers') && result.totalDebit !== undefined &&
          <p>Tổng Nợ <b>{formatMoney(result.totalDebit)}</b> · Tổng Có <b>{formatMoney(result.totalCredit)}</b></p>}
        {!!result.suspects?.length && <div className="msg error" role="status"><b>{result.suspects.length} điểm nghi nhập trùng</b>{dated ? ':' : ' (chỉ nhắc, không chặn):'}
          <ul>{result.suspects.slice(0, 50).map(s => <li key={s}>{s}</li>)}</ul>{result.suspects.length > 50 && <p>Còn {result.suspects.length - 50} điểm nữa, xem lại tệp.</p>}
          {dated && !result.committed && <>
            <p>Cùng số liệu đã nhập thì không nhập lại. Nếu đây là lô bổ sung hợp lệ, ghi lý do rồi bấm Kiểm tra lại; lý do ghi vào diễn giải chứng từ để người duyệt xem.</p>
            <label style={{ display: 'flex' }}>Lý do nhập bổ sung <input style={{ flex: 1 }} aria-label="Lý do nhập bổ sung" value={reason} onChange={e => setReason(e.target.value)} /></label></>}</div>}
        {result.notes.length > 0 && <ul>{result.notes.map((n, i) => <li key={i}>{n}</li>)}</ul>}
        {result.issues.length > 0 && <div className="scroll" style={{ maxHeight: 320 }}><table className="grid">
          <thead><tr><th>Dòng</th><th>Cột</th><th>Lỗi</th></tr></thead>
          <tbody>{result.issues.map((i, n) => <tr key={n}><td>{i.line || '—'}</td><td>{i.field}</td><td>{i.message}</td></tr>)}</tbody></table></div>}
        {result.issues.length > 0 && <ExportButton fileName="loi-nhap" sheet="Lỗi" title={`Lỗi nhập ${fileName || 'tệp'}`} columns={ISSUE_COLUMNS} rows={issueRows(result.issues)} />}
      </section>}
      {kind === 'vouchers' && <ImportedVoucherActions latest={result?.committed ? result.batchId : null} />}
      {kind === 'vouchers' && <ImportBatchHistory reload={result?.batchId ?? ''} />}
    </>
  )
}
