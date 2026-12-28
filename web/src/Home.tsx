import { useWorkQueue } from './workqueue'
import { navStore } from './nav'
import { Worklist } from './Worklist'

/** `screen` và `kind`: ô riêng cho một chiều của màn dùng chung (đơn / hóa đơn bán và mua); không có thì mở màn mang khóa `key`. */
export interface HomeScreen { key: string; group: string; label: string; screen?: string; kind?: 'Sales' | 'Purchase' }

/** Biểu tượng và mô tả ngắn của từng phân hệ trên màn hình chính (kiểu ô ứng dụng). Phân hệ không có trong bảng vẫn hiện, chỉ không có biểu tượng riêng. */
const TILE: Record<string, { icon: string; color: string; desc: string }> = {
  orders: { icon: '📝', color: '#0b5cad', desc: 'Đơn bán, đơn mua; kiểm tra tín dụng và tồn kho' },
  revenue: { icon: '🚚', color: '#1a7f37', desc: 'Lệnh bán, giao hàng, hóa đơn bán, thu tiền' },
  arap: { icon: '🧾', color: '#9a6700', desc: 'Công nợ phải thu, phải trả, phân bổ, đối chiếu' },
  procurement: { icon: '🛒', color: '#7a3db8', desc: 'Cần đặt, nhận hàng, kiểm nghiệm, chấp nhận thanh toán' },
  trade: { icon: '📄', color: '#0b7a8a', desc: 'Hóa đơn mua, hóa đơn bán, hóa đơn điện tử' },
  'contracts:Sales': { icon: '📑', color: '#0b5cad', desc: 'Hợp đồng bán: dự thảo, duyệt, đơn kế thừa, phụ lục, mốc thu tiền' },
  'contracts:Purchase': { icon: '📑', color: '#7a4b0b', desc: 'Hợp đồng mua: dự thảo, duyệt, đơn kế thừa, phụ lục, mốc trả tiền' },
  'orders:Sales': { icon: '📝', color: '#0b5cad', desc: 'Đơn bán hàng; kiểm tra tín dụng, giữ hàng theo kho' },
  'orders:Purchase': { icon: '📝', color: '#7a4b0b', desc: 'Đơn mua hàng; theo dõi nhận hàng và kiểm nghiệm' },
  'trade:Sales': { icon: '🧾', color: '#0b5cad', desc: 'Hóa đơn bán hàng, hóa đơn điều chỉnh' },
  'trade:Purchase': { icon: '🧾', color: '#7a4b0b', desc: 'Hóa đơn mua hàng; đối chiếu nhiều bên' },
  'einvoice:Sales': { icon: '🧾', color: '#0b7a8a', desc: 'Phát hành, theo dõi kết quả, thông báo sai sót' },
  'einvoice:Purchase': { icon: '📨', color: '#7a4b0b', desc: 'Hóa đơn điều chỉnh, thay thế của nhà cung cấp chờ ghi sổ' },
  discounts: { icon: '🏷️', color: '#9a6700', desc: 'Thỏa thuận theo doanh số, quyết toán cuối kỳ' },
  stock: { icon: '📦', color: '#b4531a', desc: 'Phiếu nhập, xuất, chuyển kho, kiểm kê, giá xuất' },
  production: { icon: '🏭', color: '#6b4f3a', desc: 'Định mức, lệnh sản xuất, báo công, giá thành' },
  payroll: { icon: '👥', color: '#c23b6b', desc: 'Nhận bảng lương, hàng chờ trả lương' },
  cash: { icon: '💵', color: '#1a7f37', desc: 'Phiếu thu, phiếu chi, báo có, báo nợ' },
  advances: { icon: '🧳', color: '#1a7f37', desc: 'Đề nghị, chi, quyết toán, hoàn ứng, tuổi nợ' },
  allowances: { icon: '🛡️', color: '#8250df', desc: 'Trích, hoàn nhập dự phòng nợ phải thu, hàng tồn kho' },
  cashcount: { icon: '🪙', color: '#1a7f37', desc: 'Đếm quỹ theo mệnh giá, chênh lệch, biên bản' },
  moneyforms: { icon: '🥇', color: '#1a7f37', desc: 'Kiểm kê quỹ ngoại tệ 08b-TT, bảng kê vàng tiền tệ 07-TT' },
  stockforms: { icon: '📋', color: '#b4531a', desc: 'Bảng kê mua hàng 06-VT, vật tư còn lại cuối kỳ 04-VT' },
  payrollcalc: { icon: '🧮', color: '#c23b6b', desc: 'Tính công, làm thêm giờ, bảo hiểm, thuế TNCN ngay trên phần mềm' },
  payrollforms: { icon: '📝', color: '#c23b6b', desc: 'Mẫu 02 đến 06-LĐTL: thưởng, làm thêm giờ, thuê ngoài, giao khoán' },
  assetforms: { icon: '⚖️', color: '#6b4f3a', desc: 'Biên bản đánh giá lại 04-TSCĐ' },
  salesforms: { icon: '🏪', color: '#9a6700', desc: 'Thanh toán hàng đại lý 01-BH, thẻ quầy hàng 02-BH' },
  groups: { icon: '🗂️', color: '#5f6b7a', desc: 'Nhóm đối tượng, vật tư, tài sản, kho nhiều cấp; báo cáo theo nhóm' },
  paydiscount: { icon: '🏷️', color: '#9a6700', desc: 'Trả / thu tiền trong hạn hưởng chiết khấu' },
  specialjournals: { icon: '📒', color: '#16263d', desc: 'Nhật ký bán hàng, mua hàng, thu tiền, chi tiền; xử lý bút toán trùng' },
  detailforms: { icon: '📑', color: '#1f4e5f', desc: 'Bán hàng, chi phí sản xuất, thẻ giá thành, vốn chủ sở hữu, đầu tư xây dựng, thuế GTGT' },
  services: { icon: '🧾', color: '#9a6700', desc: 'Dịch vụ mua, bán: nghiệm thu rồi lập hóa đơn' },
  salesapproval: { icon: '✅', color: '#9a6700', desc: 'Duyệt trả hàng, giảm giá, xóa nợ khó đòi' },
  equity: { icon: '🏛️', color: '#16263d', desc: 'Chủ sở hữu, góp / rút vốn, chia cổ tức, thuế TNCN' },
  bank: { icon: '🏦', color: '#0b5cad', desc: 'Lệnh thanh toán, sao kê, đối chiếu ngân hàng' },
  fx: { icon: '💱', color: '#0b7a8a', desc: 'Tỷ giá, đánh giá lại, thu chi ngoại tệ' },
  loans: { icon: '🏷️', color: '#9a6700', desc: 'Khoản vay, lịch trả nợ, lãi vay' },
  vat: { icon: '🧮', color: '#7a3db8', desc: 'Bảng kê, tờ khai thuế GTGT' },
  assets: { icon: '🏗️', color: '#6b4f3a', desc: 'Thẻ TSCĐ, ghi tăng, ghi giảm' },
  tools: { icon: '🧰', color: '#6b4f3a', desc: 'Thẻ công cụ dụng cụ, ghi tăng, ghi giảm' },
  prepaid: { icon: '🗓️', color: '#6b4f3a', desc: 'Tiền thuê, bảo hiểm, dịch vụ trả trước nhiều kỳ' },
  depreciation: { icon: '🧮', color: '#6b4f3a', desc: 'Chạy hằng tháng cho cả ba loại thẻ, đối chiếu sổ cái' },
  assetcycle: { icon: '🔁', color: '#6b4f3a', desc: 'Đề nghị mua sắm, bàn giao, bảo trì, kiểm kê' },
  vouchers: { icon: '🗂️', color: '#16263d', desc: 'Chứng từ kế toán, duyệt, ghi sổ, đảo' },
  dataentries: { icon: '🧾', color: '#16263d', desc: 'Từng dòng Nợ, Có đã ghi sổ' },
  dataaccounts: { icon: '⚖️', color: '#16263d', desc: 'Đầu kỳ, phát sinh, cuối kỳ từng tài khoản' },
  datapartners: { icon: '🤝', color: '#16263d', desc: 'Số dư, phát sinh từng đối tượng' },
  dataaging: { icon: '⏳', color: '#16263d', desc: 'Quá hạn bao nhiêu ngày' },
  datastock: { icon: '📦', color: '#16263d', desc: 'Nhập, xuất, tồn từng vật tư' },
  datainvoices: { icon: '📄', color: '#16263d', desc: 'Hóa đơn mua vào, bán ra' },
  dataassets: { icon: '🏗️', color: '#16263d', desc: 'Nguyên giá, khấu hao, còn lại' },
  dataforms: { icon: '📊', color: '#16263d', desc: 'Chỉ tiêu B01, B02, B03' },
  mainledger: { icon: '📘', color: '#16263d', desc: 'Số dư, phát sinh từng tài khoản' },
  journal: { icon: '📒', color: '#16263d', desc: 'Sổ ghi theo thời gian' },
  ledger: { icon: '📚', color: '#16263d', desc: 'Sổ cái, sổ chi tiết, sổ quỹ' },
  tb: { icon: '⚖️', color: '#16263d', desc: 'Số dư đầu kỳ, phát sinh, số dư cuối kỳ' },
  reports: { icon: '📊', color: '#0b5cad', desc: 'Bảng cân đối, kết quả kinh doanh, lưu chuyển tiền tệ' },
  reconciliation: { icon: '🔎', color: '#0f766e', desc: 'So số liệu giữa kho, công nợ, hóa đơn, thuế, sổ cái và báo cáo; mở thẳng chứng từ gây lệch' },
  analysis: { icon: '📈', color: '#0b5cad', desc: 'Cơ cấu vốn, khả năng thanh toán, hoạt động, sinh lời' },
  tax: { icon: '🧾', color: '#7a3db8', desc: 'Tờ khai GTGT, TNDN, TNCN; sổ nghĩa vụ thuế' },
  opening: { icon: '📥', color: '#5f6b7a', desc: 'Số dư tài khoản, công nợ, tồn kho, tài sản đầu kỳ' },
  catalog: { icon: '👤', color: '#5f6b7a', desc: 'Khách hàng, nhà cung cấp, nhân viên' },
  setup: { icon: '⚙️', color: '#5f6b7a', desc: 'Hạch toán tự động, vai trò tài khoản, năm tài chính, duyệt, mẫu in' },
  accounts: { icon: '📒', color: '#5f6b7a', desc: 'Cây tài khoản, thuộc tính, nhãn báo cáo' },
  items: { icon: '🏬', color: '#5f6b7a', desc: 'Kho, vật tư, hàng hóa, dịch vụ, cách tính giá xuất' },
  companybanks: { icon: '🏦', color: '#5f6b7a', desc: 'Số tài khoản ngân hàng của công ty' },
  import: { icon: '📥', color: '#5f6b7a', desc: 'Nạp danh mục, số dư đầu kỳ từ tệp' },
  periods: { icon: '📅', color: '#5f6b7a', desc: 'Khóa kỳ, kết chuyển cuối kỳ' },
  admin: { icon: '🔐', color: '#5f6b7a', desc: 'Người dùng, quyền, sao lưu, nhật ký kiểm toán' },
}

/** Màn hình chính dạng ô ứng dụng: mỗi chu trình một khối, mỗi phân hệ một ô kèm số việc đang chờ (không lưu, tính từ chứng từ nguồn). */
export function HomeLauncher({ screens }: { screens: readonly HomeScreen[] }) {
  const work = useWorkQueue()
  const groups = [...new Set(screens.filter(s => s.group).map(s => s.group))]
  const total = Object.values(work).reduce((n, w) => n + w.count, 0)
  return (
    <section aria-label="Ứng dụng">
      <h2 style={{ marginTop: 0 }}>Việc cần làm {total > 0 && <span className="badge-count">{total}</span>}</h2>
      {total === 0 && <p className="muted">Không có việc nào đang chờ ở các phân hệ bạn được xem.</p>}
      <Worklist />
      {groups.map(g => (
        <div key={g} className="app-group">
          <div className="app-group-title">{g}</div>
          <div className="app-grid">
            {screens.filter(s => s.group === g).map(s => {
              const target = s.screen ?? s.key
              const t = TILE[s.key] ?? TILE[target]; const w = s.kind ? work[`${target}:${s.kind}`] : work[target]
              return (
                <button key={s.key} className="app-tile" onClick={() => navStore.go?.(target, s.kind)} title={w?.hint}>
                  <span className="app-icon" style={{ background: t?.color ?? '#5f6b7a' }} aria-hidden>{t?.icon ?? '▪'}</span>
                  <span className="app-body">
                    <span className="app-name">{s.label}</span>
                    <span className="app-desc">{t?.desc ?? ''}</span>
                    {w && <span className="app-hint">{w.hint}</span>}
                  </span>
                  {w && <span className="badge-count" aria-label={`${w.count} việc đang chờ`}>{w.count}</span>}
                </button>
              )
            })}
          </div>
        </div>))}
    </section>
  )
}
