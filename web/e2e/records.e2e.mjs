// 27/12/2026: nhập liệu trên màn cho 12 mẫu Phụ lục I trước đây chỉ in trống và phần chi tiết của 01-LĐTL. Chốt rồi in, xuất đúng số; không sinh chứng từ kế toán nào.
import test from 'node:test'
import assert from 'node:assert/strict'
import { createHash, createHmac } from 'node:crypto'
import { readFileSync } from 'node:fs'
import { addUser, call, capture, chooseItem, ctx, goScreen, isoToday, newPartner, yearDay, open, pick, postedJournal, printed, saveDownload, stockDoc, stockIn, warehouse } from './lib.mjs'

const today = isoToday(), month = today.slice(0, 8)
const api = async (method, path, body, user = 'ketoan') => call(method, path, body, user === 'ketoan' ? ctx.preparerToken : await ctx.login(user), ctx.company)
const editor = page => page.locator('[data-section="record-editor"]')
const field = (page, name) => editor(page).getByLabel(name, { exact: true })
const fill = async (page, values) => { for (const [name, value] of Object.entries(values)) await field(page, name).fill(value) }
const shows = async (page, name, value) => { const box = field(page, name); await box.waitFor(); await page.waitForFunction(([el, v]) => (el.value ?? el.textContent) === v, [await box.elementHandle(), value]).catch(async () => assert.equal(await box.evaluate(e => e.value || e.textContent), value, name)) }
const has = (paper, ...words) => { const flat = paper.text.replace(/\s+/g, ' '); for (const w of words) assert.ok(flat.includes(w), `thiếu "${w}" trong:\n${paper.text}`) }
/** Mở màn, chọn mẫu và bấm Lập mới. */
async function start(page, screen, no) {
  await goScreen(page, screen); await page.locator('.toolbar h2').first().waitFor()
  if (no) await page.getByLabel('Mẫu cần lập').selectOption(no)
  await page.getByRole('button', { name: 'Lập mới', exact: true }).click(); await editor(page).waitFor()
}
/** Lưu và chốt; trả về dòng của chứng từ vừa chốt trong danh sách. */
async function confirm(page) {
  await editor(page).getByRole('button', { name: 'Lưu và chốt' }).click()
  await editor(page).waitFor({ state: 'detached' }).catch(async e => { throw new Error(await editor(page).innerText(), { cause: e }) })
  const number = /Đã chốt (\S+)\./.exec(await page.locator('.msg', { hasText: 'Đã chốt' }).first().innerText())[1], row = page.locator('tr', { hasText: number })
  // 01-BH: chốt xong hộp hạch toán mở ngay.
  const booking = page.locator('.modal', { hasText: 'Hạch toán bảng' })
  if (await booking.count()) { await booking.getByRole('button', { name: 'Đóng', exact: true }).last().click(); await booking.waitFor({ state: 'detached' }) }
  await row.getByText('Đã chốt', { exact: true }).waitFor(); return { number, row }
}
/** In và xuất Excel một dòng danh sách; cả hai phải có đúng các số đã nhập. */
async function output(page, row, no, title, words, cells) {
  await capture(page); await row.getByRole('button', { name: 'In', exact: true }).click()
  const p = await printed(page, no); has(p, `Mẫu số ${no}`, '99/2025/TT-BTC', title, ...words); assert.doesNotMatch(p.text, /Mẫu in nội bộ|Công báo|BẢN NHÁP|undefined|null|NaN/)
  const file = await saveDownload(page, row.getByRole('button', { name: 'Xuất Excel', exact: true }), no), xml = readFileSync(await file.path(), 'utf8')
  for (const w of [`Mẫu số ${no}`, ...cells]) assert.ok(xml.includes(w), `tệp ${no} thiếu "${w}"`)
  return p
}
/** Chứng từ do ktt lập: một kế toán trưởng khác duyệt và ghi sổ. */
async function postWithSecond(id) {
  const root = await ctx.login('admin'), other = { userName: `duyet${Date.now() % 1e8}`, password: 'Duyet-danh-gia-1' }, userId = await addUser(root, other.userName, 'Người duyệt', other.password)
  await call('POST', '/admin/grants', { userId, companyId: ctx.company, roleCode: 'CHIEF_ACCOUNTANT' }, root)
  const approver = (await call('POST', '/auth/login', other)).token; let v = await api('GET', `/vouchers/${id}`)
  for (const [step, token] of [['submit', await ctx.login('ktt')], ['approve', approver], ['post', approver]]) v = await call('POST', `/vouchers/${v.id}/${step}?rowVersion=${v.rowVersion}`, {}, token, ctx.company)
}
const vouchers = async () => (await api('GET', '/vouchers?take=1')).total ?? (await api('GET', '/vouchers')).length

test('02-LĐTL: nhập tiền thưởng từ tệp Excel, lưu nháp, chốt, nhân bản, hủy; mẫu in đúng số', async () => {
  const page = await open('ktt'), before = await vouchers(); await start(page, 'payrollforms', '02-LĐTL')
  const bytes = await page.evaluate(async () => { const { buildXlsx } = await import('/src/xlsx.ts'); return [...buildXlsx('Thuong', [{ header: 'STT' }, { header: 'Mã nhân viên' }, { header: 'Xếp loại' }, { header: 'Tiền thưởng', numeric: true }], [['1', 'NV01', 'A', '1500000'], ['2', 'NV02', 'B', '750000']])] })
  await editor(page).getByLabel('Tệp Excel của bảng').setInputFiles({ name: 'thuong.xlsx', mimeType: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet', buffer: Buffer.from(bytes) })
  await page.locator('.modal').getByRole('button', { name: 'Thêm 2 dòng' }).click()
  await shows(page, 'Số tiền dòng 1', '1.500.000'); await editor(page).locator('tfoot', { hasText: '2.250.000' }).waitFor()
  await field(page, 'Ngạch bậc, chức vụ dòng 1').fill('Tổ trưởng'); await editor(page).getByLabel('Bộ phận').fill('Xưởng băm')
  await editor(page).getByRole('button', { name: 'Lưu nháp' }).click(); await page.locator('.msg', { hasText: 'Đã lưu nháp' }).waitFor()
  await capture(page); await editor(page).getByRole('button', { name: 'In', exact: true }).click(); has(await printed(page, '02-nhap'), 'BẢN NHÁP, CHƯA CHỐT', '1.500.000')
  const { number, row } = await confirm(page)
  await output(page, row, '02-LĐTL', 'BẢNG THANH TOÁN TIỀN THƯỞNG', ['Nhân viên A', 'Tổ trưởng', '750.000', '2.250.000', 'Hai triệu hai trăm năm mươi nghìn đồng', 'Bộ phận: Xưởng băm'], ['1500000', '2250000'])
  await row.getByRole('button', { name: 'Nhân bản' }).click(); await shows(page, 'Số tiền dòng 2', '750.000'); await editor(page).getByRole('button', { name: 'Đóng' }).click()
  await row.getByRole('button', { name: 'Hủy', exact: true }).click(); await page.locator('.modal').locator('input, textarea').first().fill('Nhập nhầm quý'); await page.locator('.modal footer button').last().click()
  await row.getByText('Đã hủy', { exact: true }).waitFor(); assert.equal(await row.getByRole('button', { name: 'Hủy', exact: true }).count(), 0)
  await capture(page); await row.getByRole('button', { name: 'In', exact: true }).click(); has(await printed(page, '02-huy'), 'ĐÃ HỦY', number)
  assert.equal(await vouchers(), before)
})

test('03 đến 06-LĐTL: làm thêm giờ tự tính, thuê ngoài, hợp đồng giao khoán và thanh lý lấy từ hợp đồng', { timeout: 120_000 }, async () => {
  const page = await open('ktt'); await start(page, 'payrollforms', '03-LĐTL')
  await fill(page, { 'Mức lương nhân với hệ số': '2600000', 'Số ngày làm việc trong tháng': '26', 'Số giờ làm việc trong ngày': '8', 'Hệ số ngày làm việc (%)': '150', 'Hệ số thứ bảy, chủ nhật (%)': '200' })
  await chooseItem(page, field(page, 'Nhân viên dòng 1'), 'NV01'); await fill(page, { 'Hệ số lương dòng 1': '4', 'Giờ ngày làm việc dòng 1': '10', 'Giờ thứ bảy, chủ nhật dòng 1': '4' })
  await shows(page, 'Tiền lương tháng dòng 1', '10.400.000').catch(async () => assert.equal(await field(page, 'Tiền lương tháng dòng 1').getAttribute('placeholder'), '10.400.000'))
  await shows(page, 'Thực được thanh toán dòng 1', '1.150.000')
  let r = await confirm(page); await output(page, r.row, '03-LĐTL', 'BẢNG THANH TOÁN TIỀN LÀM THÊM GIỜ', ['Nhân viên A', '10.400.000', '750.000', '400.000', '1.150.000'], ['1150000'])

  await start(page, 'payrollforms', '04-LĐTL'); await fill(page, { 'Họ và tên người thuê': 'Trần Văn Thử', 'Tỷ lệ thuế khấu trừ (%)': '10', 'Họ và tên dòng 1': 'Lê Thị Thử', 'Công việc thuê dòng 1': 'Bốc xếp', 'Số công, khối lượng dòng 1': '12,5', 'Đơn giá dòng 1': '350000' })
  await shows(page, 'Còn được nhận dòng 1', '3.937.500')
  r = await confirm(page); await output(page, r.row, '04-LĐTL', 'BẢNG THANH TOÁN TIỀN THUÊ NGOÀI', ['Trần Văn Thử', 'Lê Thị Thử', '12,5', '4.375.000', '437.500', '3.937.500'], ['4375000', '3937500'])

  await start(page, 'payrollforms', '05-LĐTL'); await fill(page, { 'Phương thức giao khoán': 'Khoán gọn', 'Thời gian thực hiện hợp đồng': '30 ngày', 'Nội dung công việc khoán': 'Sơn nhà kho\nDọn mặt bằng', 'Số tiền khoán': '9000000' })
  await fill(page, { 'Bên giao khoán: họ tên': 'Nguyễn Giao', 'Bên nhận khoán: họ tên': 'Phạm Nhận' })
  const contract = await confirm(page); await output(page, contract.row, '05-LĐTL', 'HỢP ĐỒNG GIAO KHOÁN', ['Nguyễn Giao', 'Phạm Nhận', 'Khoán gọn', 'Sơn nhà kho', 'Dọn mặt bằng'], ['Khoán gọn'])

  await start(page, 'payrollforms', '06-LĐTL'); await chooseItem(page, field(page, 'Hợp đồng giao khoán'), contract.number)
  await shows(page, 'Hợp đồng số', contract.number); await shows(page, 'Giá trị hợp đồng đã thực hiện', '9.000.000'); await fill(page, { 'Bên giao khoán đã thanh toán': '4000000', 'Tiền phạt do bên nhận khoán vi phạm': '500000' })
  await editor(page).getByText('4.500.000').first().waitFor()
  r = await confirm(page); await output(page, r.row, '06-LĐTL', 'BIÊN BẢN THANH LÝ', [contract.number, 'Nguyễn Giao', '9.000.000', '4.000.000', '500.000', '4.500.000'], ['4.500.000'])
})

test('07-TT, 08b-TT: bảng kê vàng; kiểm kê ngoại tệ lấy số dư từ sổ quỹ và tính chênh lệch', async () => {
  const page = await open('ktt'), code = 'CASHUSD'
  const usd = (await api('GET', '/accounts')).find(a => a.code === code)?.id ?? (await api('POST', '/accounts', { parentCode: null, code, name: 'Tiền mặt USD (thử)', cashKind: 'Cash' }, 'ktt')).id
  await postedJournal('Nhập quỹ USD thử', [{ accountId: usd, side: 'D', amount: '2500000', foreignCurrency: 'USD', foreignAmount: '100', exchangeRate: '25000' }, { accountId: ctx.A('RETAINED'), side: 'C', amount: '2500000' }])
  const before = await vouchers()
  await start(page, 'moneyforms', '07-TT'); await fill(page, { 'Tên, loại, quy cách, phẩm chất dòng 1': 'Vàng miếng thử', 'Đơn vị tính dòng 1': 'chỉ', 'Số lượng dòng 1': '1,125', 'Đơn giá dòng 1': '8000000' })
  let r = await confirm(page); await output(page, r.row, '07-TT', 'BẢNG KÊ', ['Vàng miếng thử', '1,125', '9.000.000'], ['9000000'])
  await start(page, 'moneyforms', '08b-TT'); await chooseItem(page, field(page, 'Tài khoản quỹ'), code); await field(page, 'Loại ngoại tệ').selectOption('USD')
  await fill(page, { 'Tỷ giá tính ra VNĐ': '25000', 'Loại dòng 1': 'Tờ 20 USD', 'Số lượng dòng 1': '4', 'Mệnh giá, đơn giá dòng 1': '20', 'Đại diện kế toán': 'Kế toán thử', 'Kết luận sau khi kiểm kê quỹ': 'Chờ xử lý' })
  await shows(page, 'Sổ quỹ: số nguyên tệ', '100'); await shows(page, 'Kiểm kê: số nguyên tệ', '80'); await shows(page, 'Chênh lệch nguyên tệ (sổ trừ kiểm kê)', '20')
  r = await confirm(page); await output(page, r.row, '08b-TT', 'BẢNG KIỂM KÊ QUỸ', ['Tờ 20 USD', '2.500.000', '2.000.000', '500.000', 'Kế toán thử', 'Chờ xử lý'], ['2000000'])
  assert.equal(await vouchers(), before)
})

test('04-VT, 06-VT: chọn vật tư thì điền tên, đơn vị; nhập tên hàng ngoài danh mục cũng được', async () => {
  const page = await open('ktt'); await start(page, 'stockforms', '06-VT'); await field(page, 'Họ và tên người mua').fill('Người mua thử')
  await chooseItem(page, field(page, 'Vật tư trong danh mục dòng 1'), 'DAMSX'); await shows(page, 'Tên, quy cách, phẩm chất dòng 1', 'Dăm thành phẩm tự sản xuất (thử)'); await shows(page, 'Đơn vị tính dòng 1', 'MT')
  await fill(page, { 'Số lượng dòng 1': '2,5', 'Đơn giá dòng 1': '1200000' }); await editor(page).getByRole('button', { name: 'Thêm dòng' }).click()
  await fill(page, { 'Tên, quy cách, phẩm chất dòng 2': 'Dây buộc', 'Địa chỉ mua hàng dòng 2': 'Chợ thử', 'Thành tiền dòng 2': '150000' })
  let r = await confirm(page); await output(page, r.row, '06-VT', 'BẢNG KÊ MUA HÀNG', ['Người mua thử', '3.000.000', 'Dây buộc', 'Chợ thử', '3.150.000'], ['3150000'])
  await start(page, 'stockforms', '04-VT'); await chooseItem(page, field(page, 'Vật tư dòng 1'), 'GOKEO'); await fill(page, { 'Để lại sử dụng dòng 1': '3', 'Nhập lại kho dòng 1': '1,5' }); await shows(page, 'Tổng dòng 1', '4,5')
  await editor(page).getByRole('button', { name: 'Lưu và chốt' }).click(); await editor(page).locator('.msg.error', { hasText: 'bộ phận' }).waitFor()   // thiếu ô bắt buộc: bản nháp vẫn còn
  await editor(page).getByLabel(/^Bộ phận/).fill('Tổ băm dăm'); r = await confirm(page); await output(page, r.row, '04-VT', 'VẬT TƯ CÒN LẠI CUỐI KỲ', ['Tổ băm dăm', 'Gỗ keo nguyên liệu', '4,5', '1,5'], ['Gỗ keo nguyên liệu'])
})

test('04-TSCĐ: giá trị ghi sổ lấy từ thẻ, tính chênh lệch; chốt rồi chọn lý do, xem trước, lập nháp; ghi sổ thì thẻ đổi, hủy hạch toán thì trở lại', async () => {
  await postedJournal('Mua máy để đánh giá lại', [{ accountId: ctx.A('FA'), side: 'D', amount: '6000000' }, { accountId: ctx.A('RETAINED'), side: 'C', amount: '6000000' }])
  const line = (await api('GET', `/assets/cost-candidates?accountId=${ctx.A('FA')}`)).find(l => Number(l.lineAmount) - Number(l.assigned) >= 6000000), code = `DGL-${Date.now()}`
  const asset = await api('POST', '/assets', { code, name: 'Máy đánh giá thử', class: 'FixedAsset', assetAccountId: ctx.A('FA'), accumulatedAccountId: ctx.A('FA_ACC'), expenseAccountId: ctx.A('DEP_EXP'), proration: 'FullMonth', residualValue: '0', usefulLifeMonths: 60, inServiceDate: today, costSources: [{ journalLineId: line.journalLineId, amount: '6000000' }] })
  await api('POST', `/assets/${asset.id}/activate`, {}, 'ktt')
  const page = await open('ktt'), before = await vouchers(); await start(page, 'assetforms')
  await chooseItem(page, field(page, 'Tài sản dòng 1'), code); await shows(page, 'Sổ: nguyên giá dòng 1', '6.000.000')
  await fill(page, { 'Quyết định số': 'QD-01', 'Ngày quyết định': today, 'Cơ quan, người ra quyết định': 'Giám đốc', 'Đánh giá lại: nguyên giá dòng 1': '7500000', 'Đánh giá lại: hao mòn dòng 1': '0', 'Kết luận': 'Tăng theo giá thị trường' }); await editor(page).locator('[aria-label^="Chủ tịch Hội đồng"]').first().fill('Chủ tịch thử')
  await shows(page, 'Chênh lệch còn lại dòng 1', '1.500.000')
  // Chốt xong hộp chọn lý do mở ngay; đóng lại thì chưa có chứng từ nào, vẫn in được.
  await editor(page).getByRole('button', { name: 'Lưu và chốt' }).click()
  const box = page.locator('.modal', { hasText: 'Hạch toán biên bản' }); await box.waitFor()
  assert.ok(await box.getByRole('button', { name: 'Lập chứng từ nháp' }).isDisabled())
  await box.getByRole('button', { name: 'Đóng', exact: true }).last().click(); await box.waitFor({ state: 'detached' })
  const number = /Đã chốt (\S+)\./.exec(await page.locator('.msg', { hasText: 'Đã chốt' }).first().innerText())[1], r = { number, row: page.locator('tr', { hasText: number }) }
  await output(page, r.row, '04-TSCĐ', 'ĐÁNH GIÁ LẠI', [code, 'Máy đánh giá thử', '6.000.000', '7.500.000', '1.500.000', 'QD-01', 'Chủ tịch thử'], ['7500000', '1500000'])
  const cost = async () => Number((await api('GET', `/assets?asOf=${today}`, null, 'ktt')).find(a => a.id === asset.id).originalCost)
  assert.equal(await vouchers(), before); assert.equal(await cost(), 6000000)

  // Công ty chưa khai tài khoản 412 thì báo đúng vai trò còn thiếu và có nút mở chỗ khai.
  await r.row.getByRole('button', { name: 'Lập chứng từ', exact: true }).click(); await box.getByLabel('Lý do đánh giá lại').selectOption('StateDecision')
  await box.locator('.msg.error', { hasText: 'ASSET_REVALUATION' }).waitFor()
  const role = `REVAL${Date.now() % 1e6}`
  await api('POST', '/accounts', { code: role, name: 'Chênh lệch đánh giá lại thử', parentCode: null, isPostable: true }, 'ktt'); await api('POST', '/rules/role-mappings', { roleCode: 'ASSET_REVALUATION', accountCode: role }, 'ktt')
  await box.getByRole('button', { name: 'Xem lại' }).click(); await box.locator('td', { hasText: role }).waitFor()
  assert.match((await box.innerText()).replace(/\s+/g, ' '), /1\.500\.000/)
  const left = box.getByLabel(`Số tháng còn lại ${code}`); await left.fill('30'); await left.press('Tab')
  await page.waitForFunction(() => document.querySelector('.modal input')?.placeholder === '30')
  if (process.env.E2E_OUT) await page.screenshot({ path: `${process.env.E2E_OUT}/danh-gia-lai.png` })
  await box.getByRole('button', { name: 'Lập chứng từ nháp' }).click(); await box.waitFor({ state: 'detached' })
  const draft = (await api('GET', '/form-records?area=asset&from=1900-01-01&to=2200-12-31', null, 'ktt')).find(x => x.number === r.number).booking
  assert.equal(draft.status, 'Draft'); assert.equal(await cost(), 6000000); await r.row.getByRole('button', { name: draft.number }).waitFor()
  // Người lập không tự duyệt được: một kế toán trưởng khác duyệt và ghi sổ.
  await postWithSecond(draft.voucherId)
  assert.equal(await cost(), 7500000)
  await page.getByRole('button', { name: 'Tải lại' }).click(); await r.row.getByText('Đã ghi sổ').waitFor()
  await r.row.getByRole('button', { name: 'Hủy hạch toán' }).click(); await page.locator('.modal input, .modal textarea').first().fill('Thử hủy'); await page.locator('.modal footer button.primary').click()
  await page.locator('.msg', { hasText: 'Đã hủy hạch toán' }).waitFor(); assert.equal(await cost(), 6000000)
})

test('01-BH: gửi hàng qua phiếu xuất, chốt bảng rồi lập hóa đơn bán và giá vốn nháp; ghi sổ thì hàng đang gửi giảm', async () => {
  const code = `DLG${Date.now() % 1e6}`
  await api('POST', '/accounts', { code, name: 'Hàng gửi đi bán thử', parentCode: null, isPostable: true }, 'ktt'); await api('POST', '/rules/role-mappings', { roleCode: 'CONSIGNMENT_GOODS', accountCode: code }, 'ktt')
  const goodsOut = (await api('GET', '/accounts')).find(a => a.code === code).id, kh = await newPartner('Customer'), item = ctx.item('DAM')
  await stockIn(item, '10', '5000000')
  await stockDoc({ type: 'Issue', warehouseId: await warehouse('K-AVG'), partnerId: kh.id, lines: [{ itemId: item, quantity: '4', counterAccountId: goodsOut }] })
  const page = await open('ktt'); await start(page, 'salesforms', '01-BH')
  await editor(page).getByLabel('Kỳ từ ngày').fill(`${month}01`); await editor(page).getByLabel('Kỳ đến ngày').fill(today); await pick(editor(page).getByLabel(/^Bên kia/), kh.id)
  await fill(page, { 'Hợp đồng số': 'DL-02', 'Ngày hợp đồng': today }); await chooseItem(page, field(page, 'Hàng trong danh mục dòng 1'), 'DAM')
  await fill(page, { 'Nhận trong kỳ dòng 1': '4', 'Đã bán dòng 1': '4', 'Đơn giá dòng 1': '1100000' })
  await editor(page).getByRole('button', { name: 'Lưu và chốt' }).click()
  const box = page.locator('.modal', { hasText: 'Hạch toán bảng' }), stepRow = label => box.locator('tr', { hasText: label }); await box.waitFor()

  await stepRow('Giá vốn hàng đã bán').getByRole('button', { name: 'Lập nháp' }).click(); await box.getByRole('button', { name: 'Xem trước' }).click()
  await box.locator('td', { hasText: code }).waitFor(); if (process.env.E2E_OUT) await page.screenshot({ path: `${process.env.E2E_OUT}/dai-ly.png` })
  await box.getByRole('button', { name: 'Lập bản nháp' }).click(); await stepRow('Giá vốn hàng đã bán').locator('button.link').waitFor()
  await stepRow('Doanh thu hàng đã bán').getByRole('button', { name: 'Lập nháp' }).click()
  await box.getByLabel('Thuế suất GTGT', { exact: true }).fill('10'); await box.getByLabel('Số tiền trên bảng đã gồm thuế').check()
  await box.getByLabel('Ký hiệu hóa đơn').fill('1C26DLY'); await box.getByLabel('Số hóa đơn').fill(String(Date.now() % 1e7)); await box.getByRole('button', { name: 'Xem trước' }).click()
  await box.getByText('4.000.000').waitFor(); await box.getByText('400.000', { exact: true }).waitFor()
  await box.getByRole('button', { name: 'Lập bản nháp' }).click(); await stepRow('Doanh thu hàng đã bán').locator('button.link').waitFor()

  const number = /Hạch toán bảng (\S+),/.exec(await box.locator('h3').innerText())[1], id = (await api('GET', `/form-records?area=sales&from=1900-01-01&to=2200-12-31`, null, 'ktt')).find(r => r.number === number).id, steps = await api('GET', `/form-records/${id}/consignment`, null, 'ktt')
  assert.deepEqual(steps.map(s => [s.step, s.document?.type ?? null, s.document?.status ?? null]), [['Sale', 'invoice', 'Draft'], ['CostOfSale', 'voucher', 'Draft'], ['Commission', null, null]])
  const out = async () => { const g = (await api('GET', `/form-records/consignment/goods?asOf=${today}`, null, 'ktt')).rows.find(r => r.partnerId === kh.id); return [Number(g.quantity), Number(g.value)] }
  const [quantity, value] = await out(); assert.equal(quantity, 4); assert.ok(value > 0)
  await postWithSecond(steps[1].document.id); assert.deepEqual(await out(), [0, 0])
  // Mở hóa đơn vừa lập từ hộp hạch toán.
  await stepRow('Doanh thu hàng đã bán').getByRole('button', { name: steps[0].document.number }).click(); await page.getByText(steps[0].document.number).first().waitFor()
})
test('01-BH, 02-BH: hàng đại lý theo kỳ, thẻ quầy hàng; lấy số tồn và nợ của kỳ đã chốt trước', async () => {
  const kh = await newPartner('Customer'), page = await open('ktt'); await start(page, 'salesforms', '01-BH')
  const from = `${month}01`, mid = `${month}10`, next = `${month}11`
  const header = async (a, b) => { await editor(page).getByLabel('Kỳ từ ngày').fill(a); await editor(page).getByLabel('Kỳ đến ngày').fill(b); await pick(editor(page).getByLabel(/^Bên kia/), kh.id); await fill(page, { 'Hợp đồng số': 'DL-01', 'Ngày hợp đồng': from }) }
  await header(from, mid); await chooseItem(page, field(page, 'Hàng trong danh mục dòng 1'), 'DAMSX')
  await fill(page, { 'Tồn đầu kỳ dòng 1': '10', 'Nhận trong kỳ dòng 1': '5', 'Đã bán dòng 1': '8', 'Đơn giá dòng 1': '1000000', 'Tỷ lệ hoa hồng (%)': '5', 'V. Thanh toán tiền mặt': '7000000' })
  await shows(page, 'Tồn cuối kỳ dòng 1', '7')
  let r = await confirm(page); await output(page, r.row, '01-BH', 'BẢNG THANH TOÁN HÀNG ĐẠI LÝ, KÝ GỬI', ['DL-01', kh.code, '8.000.000', '400.000', '7.000.000', '600.000'], ['8000000', 'nợ lại (VI = III - IV - V): 600.000 đồng'])
  await start(page, 'salesforms', '01-BH'); await header(next, today > next ? today : next); await editor(page).getByRole('button', { name: 'Lấy số kỳ trước' }).click()
  await shows(page, 'II. Nợ các kỳ trước', '600.000'); assert.ok(await editor(page).locator('tbody [aria-label^="Tồn đầu kỳ"]').evaluateAll(els => els.some(e => e.value === '7')))
  await editor(page).getByRole('button', { name: 'Đóng' }).click()
  await start(page, 'salesforms', '02-BH'); await chooseItem(page, field(page, 'Hàng trong danh mục'), 'DAMSX'); await shows(page, 'Tên hàng', 'Dăm thành phẩm tự sản xuất (thử)')
  await fill(page, { 'Đơn giá': '20000', 'Quầy hàng': 'Quầy 1', 'Ngày dòng 1': today, 'Người bán hàng dòng 1': 'Người bán thử', 'Tồn đầu ngày (ca) dòng 1': '30', 'Nhập từ kho dòng 1': '10', 'Bán: lượng dòng 1': '12' })
  await shows(page, 'Tồn cuối ngày (ca) dòng 1', '28')
  r = await confirm(page); await output(page, r.row, '02-BH', 'THẺ QUẦY HÀNG', ['Người bán thử', '240.000', '28'], ['240000'])
})

test('01-LĐTL: phần chi tiết gắn với bảng lương đã nhận, in đủ cột; người không có quyền xem lương không thấy', async () => {
  const sorted = v => (Array.isArray(v) ? v.map(sorted) : v && typeof v === 'object' ? Object.fromEntries(Object.keys(v).sort().map(k => [k, sorted(v[k])])) : v), text = v => JSON.stringify(sorted(v)), id = `CT-${Date.now()}`
  const key = await api('POST', '/exchange/keys', { sourceSystem: 'LUONGCT', keyId: 'K2' }, 'ktt'), zero = { social_insurance: '0', health_insurance: '0', unemployment_insurance: '0' }
  const p = { schema_version: '1.0', package_id: id, event_id: `${id}-e`, source_system: 'LUONGCT', company_code: 'DEV01', created_at: `${today}T09:00:00+07:00`, document_type: 'payroll', source_id: id, source_version: '1',
    payload: { period_from: `${month}01`, period_to: today, posting_date: today, description: 'Lương chi tiết thử', employees: [{ employee_code: 'NV01', expense_group: 'GENERAL', gross: '9000000', net: '8280000', deductions: { ...zero, social_insurance: '720000' }, employer: { ...zero } }] } }
  p.checksum = { algorithm: 'SHA-256', value: createHash('sha256').update(text(p.payload)).digest('hex') }; p.auth = { method: 'HMAC-SHA256', key_id: 'K2' }; p.auth.signature = createHmac('sha256', Buffer.from(key.secretBase64 ?? key.secret, 'base64')).update(text(p)).digest('base64')
  await api('POST', '/payroll/import?commit=true', p)
  const page = await open('ktt'); await goScreen(page, 'payroll'); const row = page.locator('tr', { hasText: id }).first(); await row.getByRole('button', { name: 'Chi tiết 01-LĐTL' }).click(); await editor(page).waitFor()
  await fill(page, { 'Hệ số dòng 1': '3,33', 'Số công dòng 1': '25,5', 'Lương thời gian dòng 1': '8000000', 'Phụ cấp khác dòng 1': '900000', 'Tạm ứng kỳ I dòng 1': '2000000' })
  await editor(page).getByRole('button', { name: 'Lưu và chốt' }).click(); await editor(page).locator('.msg.error').waitFor()   // 8.900.000 khác lương gộp 9.000.000
  await fill(page, { 'Phụ cấp khác dòng 1': '1000000' }); await editor(page).getByRole('button', { name: 'Lưu và chốt' }).click(); await editor(page).waitFor({ state: 'detached' })
  await capture(page); await row.getByRole('button', { name: 'In', exact: true }).click(); has(await printed(page, '01-chi-tiet'), 'BẢNG THANH TOÁN TIỀN LƯƠNG', '3,33', '25,5', '8.000.000', '1.000.000', '9.000.000', '2.000.000', '720.000', '6.280.000')
  const file = await saveDownload(page, row.getByRole('button', { name: 'Xuất Excel', exact: true }), '01-chi-tiet'); assert.ok(readFileSync(await file.path(), 'utf8').includes('6280000'))
  await row.getByRole('button', { name: 'Chi tiết 01-LĐTL' }).click(); await editor(page).locator('h3', { hasText: 'đã chốt' }).waitFor(); assert.equal(await editor(page).getByRole('button', { name: 'Lưu nháp' }).count(), 0)
  const other = await open('ketoan'); await goScreen(other, 'payroll'); await other.locator('tr', { hasText: id }).first().waitFor(); assert.equal(await other.getByRole('button', { name: 'Chi tiết 01-LĐTL' }).count(), 0)
  for (const path of [`/form-records?area=payroll&from=${yearDay('01-01')}&to=${yearDay('12-31')}`, '/form-records/catalog?area=payroll', `/form-records/by-sheet/${ctx.company}`]) await assert.rejects(api('GET', path), /403/)
})
