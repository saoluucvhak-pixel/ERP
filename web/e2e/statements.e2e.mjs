// V13.6 IN04: bản in trọn bộ báo cáo tài chính của từng chế độ giữ đúng nhãn cột, căn cứ ban hành và phần ký của mẫu trong Công báo.
import test from 'node:test'
import assert from 'node:assert/strict'
import { addUser, answerConfirms, browser, call, capture, creds, goScreen, labelled, opened, printed, saveDownload, visible, WEB } from './lib.mjs'

const PW = 'E2e-Statement-Pass-1', YEAR = new Date().getFullYear(), LAST = YEAR - 1
const admin = async () => (await call('POST', '/auth/login', { userName: 'admin', password: creds.users.admin })).token

/** Công ty thử theo một chế độ: danh mục tài khoản đề xuất, hai niên độ và ít nghiệp vụ đủ để B01, B02, B03 có số. */
async function companyOf(regime, name) {
  const root = await admin(), code = `${regime}${Date.now().toString(36).slice(-5)}`.toUpperCase(), user = `ke${code}`.toLowerCase()
  const version = (await call('POST', '/admin/regime-versions', { regimeCode: regime, regimeName: `Chế độ ${regime}`, versionCode: `BCTC-${code}`, effectiveFrom: '2017-01-01', effectiveTo: null, sources: [{ ruleGroup: 'BCTC', documentNo: regime }] }, root)).id
  const company = (await call('POST', '/admin/companies', { code, name, taxCode: '0100000001', functionalCurrency: 'VND', regimeVersionId: version }, root)).id
  await call('PUT', `/admin/companies/${company}`, { name, taxCode: '0100000001', address: 'Số 1 đường Thử Nghiệm, phường Giả Lập, tỉnh Mẫu' }, root)
  const users = [user, `d${user}`]
  for (const u of users) { const userId = await addUser(root, u, u, PW); for (const roleCode of ['ADMIN', 'CHIEF_ACCOUNTANT']) await call('POST', '/admin/grants', { userId, companyId: company, roleCode }, root) }
  const [t1, t2] = await Promise.all(users.map(async userName => (await call('POST', '/auth/login', { userName, password: PW })).token)), as = (m, p, b, t = t1) => call(m, p, b, t, company)
  for (const y of [LAST, YEAR]) await as('POST', '/fiscal-years', { code: String(y), startDate: `${y}-01-01`, endDate: `${y}-12-31` })
  const chart = await as('GET', `/regime-changes/chart?regime=${regime}`)
  await as('POST', '/import/accounts', { rows: chart.rows ?? chart, commit: true })
  const accounts = await as('GET', '/accounts'), A = start => accounts.filter(a => a.isPostable && a.code.startsWith(start)).sort((a, b) => a.code.localeCompare(b.code))[0].id
  const partner = (await as('POST', '/partners', { code: 'KH1', name: 'Khách hàng thử', roles: 'Customer, Supplier', taxCode: null })).id
  const entry = async (date, description, lines, voucherType = 'GJ') => {
    let v = await as('POST', '/vouchers', { voucherType, voucherDate: date, postingDate: date, description, lines: lines.map(([account, side, amount, partnerId]) => ({ accountId: A(account), side, amount, partnerId })) })
    for (const [step, t] of [['submit', t1], ['approve', t2], ['post', t2]]) v = await as('POST', `/vouchers/${v.id}/${step}?rowVersion=${v.rowVersion}`, {}, t)
  }
  for (const [y, k] of [[LAST, 1], [YEAR, 2]]) {
    const n = x => String(x * k)
    if (y === LAST) await entry(`${y}-01-05`, 'Góp vốn', [['112', 'D', '985000000000'], ['4111', 'C', '985000000000']])
    await entry(`${y}-02-10`, 'Mua tài sản cố định', [['211', 'D', n(120000000)], ['112', 'C', n(120000000)]])
    await entry(`${y}-05-12`, 'Bán hàng', [['131', 'D', n(345678901), partner], ['511', 'C', n(345678901)]])
    await entry(`${y}-05-20`, 'Thu tiền bán hàng', [['112', 'D', n(200000000)], ['131', 'C', n(200000000), partner]])
    await entry(`${y}-06-15`, 'Chi phí quản lý', [['6422', 'D', n(45000000)], ['112', 'C', n(45000000)]])
    await entry(`${y}-11-30`, 'Khấu hao', [[regime === 'TT99' ? '6424' : '6422', 'D', n(10000000)], ['2141', 'C', n(10000000)]])
    // Kết chuyển cuối năm để bảng cân; mẫu B02 không tính chứng từ kết chuyển.
    const cost = regime === 'TT99' ? [['6422', 'C', n(45000000)], ['6424', 'C', n(10000000)]] : [['6422', 'C', n(55000000)]]
    await entry(`${y}-12-31`, 'Kết chuyển', [['511', 'D', n(345678901)], ...cost, ['4212', 'C', n(290678901)]], 'CLS')
  }
  return { code, user, as }
}

async function openAs({ user, code }) {
  const page = await browser.newPage(), log = []
  page.on('console', m => log.push(`[${m.type()}] ${m.text()}`)); page.on('pageerror', e => log.push(`[pageerror] ${e.message}`)); opened.push({ page, log }); await answerConfirms(page)
  await page.goto(WEB + '/'); await page.fill('input[type=text], input:not([type])', user); await page.fill('input[type=password]', PW); await page.click('button:has-text("Đăng nhập")')
  await page.locator(`button:has-text("${code}"), .quick-add-btn`).first().waitFor()
  if (!await page.locator('.quick-add-btn').count()) await page.locator('button', { hasText: code }).first().click()
  await page.waitForSelector('.quick-add-btn'); await goScreen(page, 'reports')
  return page
}

/** Xem trọn bộ rồi in, như người dùng bấm. */
async function printPack(page, codes, from, to, name) {
  await labelled(page, 'Từ ngày').locator('input').fill(from); await labelled(page, 'Đến ngày').locator('input').fill(to)
  const pick = page.getByRole('button', { name: /^Chốt trọn bộ/ }); await pick.click()
  if (!await page.getByRole('button', { name: 'Xem trọn bộ' }).count()) await pick.click()
  for (const c of codes) await page.locator('label', { hasText: `${c} v` }).locator('input').first().check()
  await page.getByRole('button', { name: 'Xem trọn bộ' }).click()
  await page.waitForFunction(() => [...document.querySelectorAll('button')].some(b => b.textContent === 'In trọn bộ' && !b.disabled))
  await capture(page); await page.getByRole('button', { name: 'In trọn bộ' }).click()
  const p = await printed(page, name); await pick.click()
  return p
}
const has = (p, ...parts) => { for (const x of parts) assert.ok(p.text.toLowerCase().includes(x.toLowerCase()), `thiếu "${x}" trong:\n${p.text.slice(0, 1500)}`) }
const lacks = (p, ...parts) => { for (const x of parts) assert.ok(!p.text.toLowerCase().includes(x.toLowerCase()), `không được có "${x}"`) }

test('IN04: bộ TT99 năm, giữa niên độ đầy đủ và tóm lược, không hoạt động liên tục', async () => {
  const c = await companyOf('TT99', 'Công ty Cổ phần Thử nghiệm Mẫu in Báo cáo')
  const all = (await c.as('GET', `/report-library?date=${YEAR}-12-31`)), codes = (all.forms ?? all.items ?? all).map(x => x.code)
  await c.as('POST', '/report-library/load', { date: `${YEAR}-12-31`, codes })
  const outline = await c.as('POST', '/report-narratives', { input: { fromDate: `${YEAR}-01-01`, toDate: `${YEAR}-12-31`, section: 'IV.1', title: 'Chính sách kế toán', content: 'Đoạn thuyết minh thử, dài nhiều dòng để kiểm tra ngắt trang. '.repeat(120), responsiblePerson: '', sourceReference: '', relatedLines: '', reviewedAfterCarry: false }, rowVersion: null })
  assert.ok(outline)
  const page = await openAs(c), full = [`${YEAR}-01-01`, `${YEAR}-12-31`]
  const y = await printPack(page, ['B01-DN', 'B02-DN', 'B03-DN', 'B03-DN-GT', ...codes.filter(x => /^B09-DN-/.test(x))], ...full, 'bctc-tt99-nam')
  has(y, 'Mẫu số B 01 - DN', 'Kèm theo Thông tư số 99/2025/TT-BTC', 'Áp dụng cho doanh nghiệp đáp ứng giả định hoạt động liên tục', 'Số cuối năm', 'Số đầu năm', 'Năm nay', 'Năm trước', 'Phê duyệt, ngày', 'Theo phương pháp gián tiếp', 'Chính sách kế toán', 'Mẫu số B 09 - DN')
  lacks(y, 'Kỳ so sánh', 'Dư Nợ 111', 'Phát sinh Có 511', 'Người lập biểu')
  has(await printPack(page, ['B01-DNKLT', 'B02-DNKLT', 'B03-DNKLT'], ...full, 'bctc-tt99-khong-lien-tuc'), 'Mẫu số B 01 - DNKLT', 'không đáp ứng giả định hoạt động liên tục')
  const quarter = [`${YEAR}-04-01`, `${YEAR}-06-30`]
  has(await printPack(page, ['B01A-DN', 'B02A-DN', 'B03A-DN'], ...quarter, 'bctc-tt99-quy-day-du'), 'giữa niên độ', '(Dạng đầy đủ)', 'Số cuối quý', 'Số đầu năm', 'Quý 2', 'Lũy kế từ đầu năm đến cuối quý này')
  has(await printPack(page, ['B01B-DN', 'B02B-DN', 'B03B-DN'], ...quarter, 'bctc-tt99-quy-tom-luoc'), '(Dạng tóm lược)', 'Mẫu số B 01b - DN')

  // Tệp Excel của một mẫu: lời giải thích cách lấy số không nằm ở cột Thuyết minh.
  await page.locator('label', { hasText: 'Mẫu' }).locator('select').first().selectOption({ label: (await page.locator('option', { hasText: /^B01-DN v/ }).first().textContent()) })
  await page.getByRole('button', { name: 'Chạy', exact: true }).click(); await visible(page, 'text=Chốt số liệu')
  await saveDownload(page, page.getByRole('button', { name: 'Xuất Excel' }).first(), 'bctc-tt99-B01')
})

test('IN04: bộ TT133 hai biến thể B01, không hoạt động liên tục, F01', async () => {
  const c = await companyOf('TT133', 'Công ty TNHH Nhỏ và Vừa Thử nghiệm'), date = `${YEAR}-12-31`
  const all = await c.as('GET', `/report-library?date=${date}`), codes = (all.forms ?? all.items ?? all).map(x => x.code)
  await c.as('POST', '/report-library/load', { date, codes })
  const page = await openAs(c), full = [`${YEAR}-01-01`, date]
  const a = await printPack(page, ['B01A-DNN', 'B02-DNN', 'B03-DNN', 'F01-DNN', ...codes.filter(x => /^B09-DNN-/.test(x))], ...full, 'bctc-tt133-b01a')
  has(a, 'Mẫu số B01a - DNN', 'Ban hành theo Thông tư số 133/2016/TT-BTC', 'Số cuối năm', 'Năm nay', 'Lập, ngày', 'Người lập biểu', 'Mẫu số F01 - DNN', 'Số hiệu tài khoản', 'Số phát sinh trong kỳ')
  lacks(a, 'Phê duyệt, ngày', 'Chỉ cộng tài khoản cấp 1')
  has(await printPack(page, ['B01B-DNN', 'B02-DNN', 'B03-DNN-GT'], ...full, 'bctc-tt133-b01b'), 'Mẫu số B01b - DNN', 'Theo phương pháp gián tiếp')
  has(await printPack(page, ['B01-DNNKLT', 'B02-DNN', 'B03-DNN'], ...full, 'bctc-tt133-khong-lien-tuc'), 'Mẫu số B01 - DNNKLT', 'không đáp ứng giả định hoạt động liên tục')
})
