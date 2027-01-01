// Đợt 28/12/2026: thuế ngành, phân bổ GTGT dùng chung, lịch phân bổ, bộ phận và ngân sách. Mọi ca chạy trên công ty mới chỉ có năm tài chính và vài tài khoản,
// thiết lập bằng chính các màn mới, không dựa vào dữ liệu của dev-seed.
import test from 'node:test'
import assert from 'node:assert/strict'
import { WEB, addUser, answerConfirms, browser, call, ctx, goScreen, isoToday, opened, pick, visible } from './lib.mjs'

const shot = async (page, name) => { if (process.env.E2E_OUT) await page.screenshot({ path: `${process.env.E2E_OUT}/${name}.png`, fullPage: true }) }
const DAY = '2026-01-15'

/** Công ty mới: người lập có quyền thiết lập và lập chứng từ; người duyệt riêng vì công ty bắt người duyệt khác người lập. */
async function newCompany(name) {
  const code = `TB${Date.now().toString(36).slice(-5)}`.toUpperCase(), PW = 'E2e-Thue-Ngan-Sach-1', user = `u${code}`.toLowerCase(), boss = `d${code}`.toLowerCase()
  const admin = await ctx.login('admin')
  const regimeVersionId = (await call('POST', '/admin/regime-versions', { regimeCode: 'TT99', regimeName: 'Chế độ kế toán doanh nghiệp', versionCode: code, effectiveFrom: '2025-01-01', effectiveTo: null, sources: [{ ruleGroup: 'TK', documentNo: 'TT99', issuedDate: null, article: null, url: null }] }, admin)).id
  const company = (await call('POST', '/admin/companies', { code, name, taxCode: null, functionalCurrency: 'VND', regimeVersionId }, admin)).id
  const userId = await addUser(admin, user, user, PW), bossId = await addUser(admin, boss, boss, PW)
  for (const roleCode of ['ADMIN', 'CHIEF_ACCOUNTANT', 'GL_ACCOUNTANT']) await call('POST', '/admin/grants', { userId, companyId: company, roleCode }, admin)
  await call('POST', '/admin/grants', { userId: bossId, companyId: company, roleCode: 'CHIEF_ACCOUNTANT' }, admin)
  const token = (await call('POST', '/auth/login', { userName: user, password: PW })).token, one = (m, p, b) => call(m, p, b, token, company)
  const bossToken = (await call('POST', '/auth/login', { userName: boss, password: PW })).token, two = (m, p, b) => call(m, p, b, bossToken, company)
  // Bài thử ghi ngày 2026; chứng từ nháp, xem trước thuế nhà thầu lấy ngày hôm nay nên mở tới năm hiện tại.
  for (let y = 2026; y <= Number(isoToday().slice(0, 4)); y++) await one('POST', '/fiscal-years', { code: String(y), startDate: `${y}-01-01`, endDate: `${y}-12-31` })
  for (const a of [{ code: '1111', name: 'Tiền Việt Nam', cashKind: 'Cash' }, { code: '331', name: 'Phải trả cho người bán', requiresPartner: true, balanceDisplay: 'GrossByPartner', openItemNature: 'Payable' },
    { code: '1331', name: 'Thuế GTGT được khấu trừ' }, { code: '33311', name: 'Thuế GTGT đầu ra' }, { code: '3336', name: 'Thuế tài nguyên' }, { code: '3338', name: 'Thuế khác' }, { code: '242', name: 'Chi phí trả trước' },
    { code: '6427', name: 'Chi phí dịch vụ mua ngoài' }, { code: '6428', name: 'Chi phí khác bằng tiền' }, { code: '811', name: 'Chi phí khác' }, { code: '4111', name: 'Vốn góp của chủ sở hữu' }]) await one('POST', '/accounts', { parentCode: null, ...a })
  const accounts = await one('GET', '/accounts'), A = c => accounts.find(a => a.code === c).id
  /** Chứng từ tổng hợp đã ghi sổ: người lập lập, người duyệt duyệt và ghi sổ. */
  const posted = async (description, lines, date = DAY) => {
    let v = await one('POST', '/vouchers', { voucherType: 'GJ', voucherDate: date, postingDate: date, description, lines: lines.map(([code, side, amount, partnerId]) => ({ accountId: A(code), side, amount, partnerId: partnerId ?? null })) })
    v = await one('POST', `/vouchers/${v.id}/submit?rowVersion=${v.rowVersion}`, {})
    v = await two('POST', `/vouchers/${v.id}/approve?rowVersion=${v.rowVersion}`, {})
    return two('POST', `/vouchers/${v.id}/post?rowVersion=${v.rowVersion}`, {})
  }
  const page = await browser.newPage(), log = []
  opened.push({ page, log }); page.on('console', m => log.push(m.text())); page.on('pageerror', e => log.push(e.message)); await answerConfirms(page)
  await page.goto(WEB + '/'); await page.getByLabel('Tên đăng nhập').fill(user); await page.getByLabel('Mật khẩu').fill(PW); await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
  await page.locator(`button:has-text("${code}"), .quick-add-btn`).first().waitFor()
  if (!await page.locator('.quick-add-btn').count()) await page.locator('button', { hasText: code }).first().click()
  await visible(page, '.quick-add-btn')
  return { page, one, two, A, posted, company }
}
const modalField = (page, label) => page.locator('.modal label', { hasText: label }).first().locator('input, textarea').first()
const okModal = page => page.locator('.modal footer button').last().click()

test('Bộ phận, ngân sách, kết quả theo bộ phận: khai cây bộ phận, lập và gửi duyệt ngân sách, so sánh thực hiện có dòng vượt', { timeout: 180_000 }, async () => {
  const { page, one, two, A, posted } = await newCompany('Công ty thử ngân sách')
  await goScreen(page, 'costcenters')
  await page.getByLabel('Mã bộ phận').fill('NM1'); await page.getByLabel('Tên bộ phận').fill('Nhà máy nước số 1'); await page.getByRole('button', { name: 'Thêm bộ phận' }).click()
  await page.getByText('Đã thêm bộ phận.').waitFor()
  const nm1 = (await one('GET', '/cost-centers')).find(c => c.code === 'NM1')
  await page.getByLabel('Mã bộ phận').fill('TB1'); await page.getByLabel('Tên bộ phận').fill('Trạm bơm Hòa Khánh')
  await pick(page.getByRole('combobox', { name: 'Bộ phận cấp trên', exact: true }), nm1.id, 'NM1')
  await page.getByRole('button', { name: 'Thêm bộ phận' }).click()
  await page.locator('td', { hasText: '· TB1' }).waitFor()
  const tb1 = (await one('GET', '/cost-centers')).find(c => c.code === 'TB1')
  assert.equal(tb1.parentId, nm1.id)
  await shot(page, 'bo-phan')

  await goScreen(page, 'budgets')
  await page.getByRole('button', { name: 'Lập ngân sách mới' }).click()
  const editor = page.getByLabel('Soạn ngân sách')
  await editor.getByLabel('Tên ngân sách').fill('Ngân sách chi phí 2026')
  await editor.getByLabel('Năm tài chính').selectOption({ label: 'Năm 2026' })   // công ty thử mở tới năm hiện tại; màn chọn sẵn năm nay
  await pick(editor.getByRole('combobox', { name: 'Tài khoản dòng 1' }), A('6427'), '6427')
  await pick(editor.getByRole('combobox', { name: 'Bộ phận dòng 1' }), tb1.id, 'TB1')
  await editor.getByLabel('Số tiền dòng 1').fill('10.000.000')
  await editor.getByRole('button', { name: 'Lưu nháp' }).click()
  await page.getByText('Đã lập ngân sách nháp').waitFor()
  await page.getByRole('button', { name: 'Gửi duyệt' }).click()
  await page.getByText('Đã gửi duyệt.').waitFor()
  const b = (await one('GET', '/budgets'))[0]
  assert.equal(b.status, 'Submitted')
  await two('POST', `/budgets/${b.id}/approve`, { rowVersion: b.rowVersion })
  await posted('Góp vốn', [['1111', 'D', '500000000'], ['4111', 'C', '500000000']], '2026-01-02')
  await posted('Thuê bảo trì trạm bơm', [['6427', 'D', '12000000'], ['1111', 'C', '12000000']])
  // Dòng chi phí chưa gắn bộ phận thì không vào hạn mức của TB1: gắn bộ phận qua chứng từ mới.
  let v = await one('POST', '/vouchers', { voucherType: 'GJ', voucherDate: DAY, postingDate: DAY, description: 'Điện trạm bơm', lines: [{ accountId: A('6427'), side: 'D', amount: '11000000', partnerId: null, costCenterId: tb1.id }, { accountId: A('1111'), side: 'C', amount: '11000000', partnerId: null }] })
  assert.equal(v.lines[0].costCenterId, tb1.id)
  v = await one('POST', `/vouchers/${v.id}/submit?rowVersion=${v.rowVersion}`, {}); v = await two('POST', `/vouchers/${v.id}/approve?rowVersion=${v.rowVersion}`, {}); await two('POST', `/vouchers/${v.id}/post?rowVersion=${v.rowVersion}`, {})

  await page.getByRole('button', { name: 'Thực hiện so với ngân sách' }).click()
  await page.locator('select', { has: page.locator('option', { hasText: 'Năm 2026' }) }).first().selectOption({ label: 'Năm 2026' })
  await page.getByLabel('Lũy kế đến kỳ').selectOption('12')
  await page.getByRole('button', { name: 'So sánh' }).click()
  const row = page.getByLabel('Thực hiện so với ngân sách').locator('tbody tr').first()
  await row.waitFor()
  assert.match(await row.innerText(), /6427[\s\S]*TB1[\s\S]*10\.000\.000[\s\S]*11\.000\.000[\s\S]*110[\s\S]*1\.000\.000/)
  await shot(page, 'ngan-sach-thuc-hien')

  await goScreen(page, 'costpnl')
  await page.getByLabel('Từ ngày').fill('2026-01-01'); await page.getByLabel('Đến ngày').fill('2026-12-31')
  await page.getByRole('button', { name: 'Xem', exact: true }).click()
  await page.getByLabel('Kết quả theo bộ phận').locator('td', { hasText: 'NM1' }).waitFor()
  assert.ok(await page.getByText('Chưa có bộ quy tắc kết chuyển').count() > 0, 'công ty mới chưa có bộ kết chuyển thì nói rõ, không hiện số 0 như thật')
})

test('Lịch phân bổ: lập khoản chi phí trả trước từ chứng từ gốc, xem trước, ghi sổ kỳ đầu rồi hủy lần chạy', { timeout: 180_000 }, async () => {
  const { page, one, A, posted } = await newCompany('Công ty thử phân bổ')
  await posted('Góp vốn', [['1111', 'D', '500000000'], ['4111', 'C', '500000000']], '2026-01-02')
  await posted('Mua bảo hiểm cả năm', [['242', 'D', '12000000'], ['1111', 'C', '12000000']], '2026-01-05')
  await goScreen(page, 'deferred')
  await page.getByRole('button', { name: 'Lập khoản chi phí trả trước' }).click()
  const form = page.getByLabel('Lập khoản phân bổ')
  await pick(form.getByRole('combobox', { name: 'Tài khoản chờ phân bổ' }), A('242'), '242')
  const source = form.getByLabel('Dòng chứng từ gốc')
  await page.waitForFunction(() => document.querySelector('[aria-label="Dòng chứng từ gốc"]')?.options.length > 1)
  await source.selectOption({ index: 1 })
  assert.equal(await form.getByLabel('Tổng số tiền phân bổ').inputValue(), '12.000.000')
  await form.getByLabel('Ngày bắt đầu').fill('2026-01-01'); await form.getByLabel('Số kỳ (tháng)').fill('12')
  await pick(form.getByRole('combobox', { name: 'Tài khoản nhận' }), A('6427'), '6427')
  await form.getByLabel('Nội dung').fill('Bảo hiểm tài sản 2026')
  await form.getByRole('button', { name: 'Lập khoản phân bổ' }).click()
  await page.getByText(/Đã lập khoản phân bổ/).waitFor()
  const jan = (await one('GET', '/periods')).find(p => p.startDate === '2026-01-01')
  await page.getByLabel('Kỳ phân bổ').selectOption(jan.id)
  await page.getByRole('button', { name: 'Xem trước' }).click()
  const preview = page.getByLabel('Xem trước phân bổ')
  await preview.locator('tbody tr').first().waitFor()
  assert.match(await preview.locator('tbody tr').first().innerText(), /Bảo hiểm tài sản 2026[\s\S]*12\.000\.000[\s\S]*1\.000\.000/)
  await page.getByRole('button', { name: 'Ghi sổ phân bổ' }).click()
  await page.getByText('Đã chạy phân bổ và ghi sổ bút toán.').waitFor()
  assert.equal(Number((await one('GET', '/deferred/schedules'))[0].booked), 1000000)
  await shot(page, 'lich-phan-bo')
  await page.getByRole('button', { name: 'Hủy', exact: true }).click()
  await modalField(page, 'Lý do hủy lần chạy phân bổ').fill('Chạy nhầm kỳ'); await okModal(page)
  await page.getByText('Đã hủy lần chạy phân bổ.').waitFor()
  assert.equal(Number((await one('GET', '/deferred/schedules'))[0].booked), 0)
})

test('Thuế tài nguyên: khai nguồn, biểu giá, sản lượng tháng rồi lập chứng từ nháp; thuế nhà thầu NET xem trước và lập chứng từ', { timeout: 180_000 }, async () => {
  const { page, one, A } = await newCompany('Công ty thử thuế ngành')
  for (const [roleCode, accountCode] of [['RESOURCE_TAX_PAYABLE', '3336'], ['FCT_VAT_PAYABLE', '33311'], ['FCT_CIT_PAYABLE', '3338'], ['VAT_INPUT', '1331'], ['AP_TRADE', '331']]) await one('POST', '/rules/role-mappings', { roleCode, accountCode })
  await goScreen(page, 'resourcetax', undefined, { tab: 'sources' })
  await page.getByLabel('Mã nguồn').fill('NM'); await page.getByLabel('Tên nguồn').fill('Nước mặt sông Cu Đê'); await page.getByLabel('Loại tài nguyên', { exact: true }).fill('Nước mặt')
  await pick(page.getByRole('combobox', { name: 'TK chi phí thuế tài nguyên' }), A('6428'), '6428')
  await page.getByRole('button', { name: 'Thêm nguồn' }).click()
  await page.getByText('Đã thêm nguồn khai thác.').waitFor()
  await page.getByRole('button', { name: 'Khai biểu giá…' }).click()
  await modalField(page, 'Hiệu lực từ ngày').fill('2026-01-01'); await modalField(page, 'Đơn giá tính thuế').fill('3.000'); await modalField(page, 'Thuế suất').fill('1')
  await modalField(page, 'Căn cứ').fill('QĐ 01/2026/QĐ-UBND'); await okModal(page)
  await page.getByText('Đã khai biểu giá cho NM.').waitFor()

  await page.getByRole('button', { name: 'Sản lượng, tờ khai tháng (01/TAIN)' }).click()
  const jan = (await one('GET', '/periods')).find(p => p.startDate === '2026-01-01')
  await page.getByLabel('Tháng', { exact: true }).selectOption(jan.id)
  await page.getByRole('button', { name: 'Nhập sản lượng…' }).click()
  await modalField(page, 'Sản lượng khai thác thực tế').fill('100000'); await okModal(page)
  await page.getByText('Đã lưu sản lượng NM.').waitFor()
  // 100.000 m3 × 3.000 đ × 1% = 3.000.000 đ
  assert.match(await page.getByLabel('Thuế tài nguyên tháng').locator('tbody tr').first().innerText(), /100\.000[\s\S]*3\.000\.000/)
  await page.getByRole('button', { name: 'Lập chứng từ thuế tài nguyên' }).click()
  await page.getByText(/Đã lập chứng từ nháp .*Có thuế tài nguyên phải nộp/).waitFor()
  await shot(page, 'thue-tai-nguyen')

  const partner = await one('POST', '/partners', { code: 'NT01', name: 'Foreign Software Ltd', roles: 'Supplier', taxCode: null })
  await goScreen(page, 'withholding', undefined, { tab: 'terms' })
  await pick(page.getByRole('combobox', { name: 'Nhà thầu', exact: true }), partner.id, 'NT01')
  await page.getByLabel('Số hợp đồng').fill('HĐ-2026-01'); await page.getByLabel('Nội dung công việc').fill('Bản quyền phần mềm')
  await page.getByLabel('Tỷ lệ GTGT trên doanh thu tính thuế (%)').fill('5'); await page.getByLabel('Tỷ lệ TNDN trên doanh thu tính thuế (%)').fill('10')
  await pick(page.getByRole('combobox', { name: 'TK chi phí thuế nhà thầu' }), A('6427'), '6427')
  await page.getByLabel('Căn cứ của tỷ lệ').fill('Hợp đồng, quy định thuế nhà thầu đang áp dụng')
  await page.getByRole('button', { name: 'Lưu điều khoản' }).click()
  await page.getByText('Đã khai điều khoản thuế nhà thầu.').waitFor()
  await page.getByRole('button', { name: 'Lập chứng từ thuế nhà thầu' }).click()
  const term = (await one('GET', '/withholding-tax/terms'))[0]
  await page.waitForFunction(() => document.querySelector('[aria-label="Điều khoản thuế nhà thầu"]')?.options.length > 1)
  await page.getByLabel('Điều khoản thuế nhà thầu', { exact: true }).selectOption(term.id)
  await page.getByLabel('Số tiền theo hợp đồng (đồng)').fill('100.000.000')
  await page.getByRole('button', { name: 'Xem trước' }).click()
  const calc = page.getByLabel('Tính thuế nhà thầu')
  await calc.waitFor()
  const total = (await one('POST', '/withholding-tax/preview', { termId: term.id, taxDate: isoToday(), amount: '100000000' })).totalTax
  assert.ok(Number(total) > 15000000, 'NET: doanh thu tính thuế quy đổi ngược nên thuế lớn hơn 15% giá hợp đồng')
  await page.getByRole('button', { name: 'Lập chứng từ nháp' }).click()
  await page.getByText(/Đã lập chứng từ nháp/).waitFor()
  await shot(page, 'thue-nha-thau')
})

test('GTGT: xem trước có bảng phân bổ, đánh dấu thuế đầu vào dùng chung, tạo chứng từ khấu trừ gửi kèm dấu lần xem; gợi ý B4 đưa vào khoản điều chỉnh', { timeout: 180_000 }, async () => {
  const { page, one, posted } = await newCompany('Công ty thử GTGT dùng chung')
  for (const [roleCode, accountCode] of [['VAT_INPUT', '1331'], ['VAT_OUTPUT', '33311'], ['TAX_PENALTY_EXPENSE', '811']]) await one('POST', '/rules/role-mappings', { roleCode, accountCode })
  await posted('Góp vốn', [['1111', 'D', '500000000'], ['4111', 'C', '500000000']], '2026-01-02')
  await posted('Thuế đầu vào', [['1331', 'D', '4000000'], ['1111', 'C', '4000000']])
  await posted('Thuế đầu ra', [['1111', 'D', '10000000'], ['33311', 'C', '10000000']])
  await posted('Nộp phạt chậm nộp thuế', [['811', 'D', '700000'], ['1111', 'C', '700000']])
  const jan = (await one('GET', '/periods')).find(p => p.startDate === '2026-01-01')
  await goScreen(page, 'vat', undefined, { tab: 'offset', periodId: jan.id })
  await page.getByRole('button', { name: 'Xem trước' }).click()
  await page.getByLabel('Phân bổ thuế đầu vào dùng chung').waitFor()
  await page.getByLabel('Đánh dấu thuế đầu vào').getByRole('button', { name: 'Xem dòng thuế đầu vào' }).click()
  await page.getByLabel('Đánh dấu thuế đầu vào').locator('tbody input[type=checkbox]').first().check()
  await page.getByRole('button', { name: 'Đánh dấu dùng chung' }).click()
  await modalField(page, 'Ghi chú').fill('Dùng chung cho nước sạch và dịch vụ không chịu thuế'); await okModal(page)
  await page.getByText('Dùng chung (khấu trừ theo tỷ lệ)').first().waitFor()
  await page.getByRole('button', { name: 'Xem trước' }).click()
  await page.getByLabel('Phân bổ thuế đầu vào dùng chung').getByText('Thuế đầu vào dùng chung đã đánh dấu').waitFor()
  assert.match(await page.getByLabel('Phân bổ thuế đầu vào dùng chung').innerText(), /dùng chung đã đánh dấu\s*4\.000\.000/)
  await shot(page, 'gtgt-phan-bo')
  await page.getByRole('button', { name: 'Tạo chứng từ khấu trừ' }).click()
  await page.getByText(/Đã tạo chứng từ nháp/).waitFor()

  await goScreen(page, 'tax', undefined, { tab: 'cit' })
  await page.locator('select', { has: page.locator('option', { hasText: /^2026$/ }) }).first().selectOption('2026')   // khoản phạt ghi năm 2026; màn chọn sẵn năm nay
  const panel = page.getByLabel('Gợi ý điều chỉnh B4')
  await panel.getByText('Chưa khai ngưỡng thanh toán không dùng tiền mặt').waitFor()
  await panel.getByRole('button', { name: 'Khai ngưỡng…' }).click()
  await modalField(page, 'Áp dụng từ ngày').fill('2025-07-01'); await modalField(page, 'Số tiền ngưỡng').fill('5.000.000'); await modalField(page, 'Căn cứ pháp lý').fill('Ngưỡng thanh toán không dùng tiền mặt theo quy định'); await okModal(page)
  await panel.getByText('Đã khai ngưỡng.').waitFor()
  await panel.locator('td', { hasText: 'Tiền phạt, chậm nộp' }).waitFor()
  await panel.getByRole('button', { name: 'Đưa vào' }).first().click()
  await panel.getByText('đã đưa vào').waitFor()
  assert.ok((await one('GET', '/tax/cit/2026')).adjustments.some(a => a.indicator === 'B4' && Number(a.amount) === 700000), 'khoản phạt đã thành khoản điều chỉnh B4')
  await shot(page, 'goi-y-b4')
})
