// Đợt chuẩn bị vận hành: phân bổ chi phí mua, sửa nháp điều chỉnh, dán Excel, nhắc nghi trùng, phát hành bộ báo cáo, khóa phụ lục thuế.
import test from 'node:test'
import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { readXlsx } from '../src/sheetread.ts'
import { addUser, answerConfirms, browser, call, ctx, goScreen, isoToday, labelled, newPartner, open, opened, postedInvoice, postedJournal, saveDownload, stockDoc, visible, warehouse, WEB, pick } from './lib.mjs'

const api = path => call('GET', path, null, ctx.preparerToken, ctx.company)
const button = (scope, name) => scope.getByRole('button', { name, exact: true })
const rowOf = (page, text) => page.locator('table.grid tr', { hasText: text }).last()
const paste = async (page, body) => { await button(page, 'Dán từ Excel').click(); await page.getByLabel('Bảng dán từ Excel').fill(body) }
const newItem = async tag => {
  const code = `G${tag}${Date.now().toString(36).slice(-6)}`.toUpperCase()
  await call('POST', '/items', { code, name: `Hàng thử ${code}`, unit: 'kg', inventoryAccountCode: 'INV', tracksDryness: false }, await ctx.login('ktt'), ctx.company)
  return (await api('/items')).find(i => i.code === code)
}

test('Phân bổ cước mua: chọn chi phí và phiếu nhập, xem bảng chia, người khác ghi sổ, còn hiệu lực thì không đảo được phiếu nhập', async () => {
  const it = await newItem('L'), ncc = await newPartner('Supplier'), k = await warehouse('K-AVG')
  const receipt = await stockDoc({ type: 'Receipt', partnerId: ncc.id, warehouseId: k, lines: [{ itemId: it.id, quantity: '10', amount: '100000', counterAccountId: ctx.A('GRNI') }] })
  await stockDoc({ type: 'Issue', warehouseId: k, lines: [{ itemId: it.id, quantity: '4', counterAccountId: ctx.A('EXP') }] })
  const freight = await postedJournal(`Cước vận chuyển ${it.code}`, [{ accountId: ctx.A('EXP'), side: 'D', amount: '10000' }, { accountId: ctx.A('AP'), side: 'C', amount: '10000', partnerId: ncc.id }])
  const number = (await api(`/vouchers/${freight.id}`)).number

  let page = await open('ketoan')
  await goScreen(page, 'stock', undefined, { stockTab: 'landed' })
  await button(page, 'Lập bảng phân bổ').click()
  const box = page.getByRole('dialog')
  await pick(box.getByLabel('Tài khoản đang giữ chi phí', { exact: true }).first(), ctx.A('EXP'))
  await box.getByRole('button', { name: 'Tìm chi phí và phiếu nhập' }).click()
  await box.getByLabel(`Chọn chi phí ${number}`).check()
  await box.getByLabel(`Chọn ${receipt.number} dòng 1`).check()
  await box.getByRole('button', { name: /^Lưu/ }).click()
  await visible(page, 'text=/Đã lưu bảng phân bổ PBCP/')
  const doc = (await api('/landed-costs')).find(d => d.sources[0].journalLineId && d.targets[0].stockDocumentId === receipt.id)

  page = await open('ktt')
  await goScreen(page, 'stock', undefined, { stockTab: 'landed' })
  await button(rowOf(page, doc.number), 'Xem bảng chia').click()
  const split = page.getByRole('dialog')
  assert.match(await split.innerText(), /vào tồn kho 6\.000, theo hàng đã xuất 4\.000/)
  const file = await saveDownload(page, button(split, 'Xuất Excel'), 'erp32-cuoc')
  const bytes = new Uint8Array(readFileSync(await file.path()))
  const [, detail] = await readXlsx(bytes, undefined, 1)
  assert.equal(detail[0], receipt.number)
  assert.equal(detail[1], '1')
  assert.deepEqual(detail.slice(7, 10).map(Number), [10000, 6, 6000])
  const [, inventory] = await readXlsx(bytes, undefined, 2)
  const [, issued] = await readXlsx(bytes, undefined, 3)
  assert.equal(Number(inventory[4]), 6000)
  assert.equal(Number(issued[5]), 4000)
  await button(split, 'Ghi sổ').click()
  await button(page.getByRole('dialog').last(), 'Ghi sổ').click()
  await visible(page, `text=Đã ghi sổ ${doc.number}`)
  await assert.rejects(async () => call('POST', `/stock-documents/${receipt.id}/reverse?rowVersion=${(await api(`/stock-documents/${receipt.id}`)).rowVersion}`, { reason: 'Thử', reversalDate: isoToday() }, await ctx.login('ktt'), ctx.company), new RegExp(doc.number))
})

test('Hóa đơn giảm giá còn nháp: sửa số tiền tại chỗ, không phải hủy rồi lập lại', async () => {
  const kh = await newPartner('Customer'), today = isoToday()
  const old = await postedInvoice({ kind: 'Sales', partnerId: kh.id, invoiceSeries: 'E2E', invoiceNo: `G${kh.code}`, invoiceDate: today, postingDate: today, description: 'Hóa đơn gốc', lines: [{ quantity: '1', unitPrice: '1000000', vatRate: '10', accountId: ctx.A('SALESREV'), basis: 'Quantity' }] })
  const adj = await call('POST', '/invoices/adjustments', { originalInvoiceId: old.id, purpose: 'Discount', discountKind: 'Allowance', adjustmentReason: 'PriceChange', invoiceSeries: 'E2E', invoiceNo: `D${kh.code}`, invoiceDate: today, postingDate: today, description: 'Giảm giá', lines: [{ originalLineNo: 1, amount: '100000' }] }, ctx.preparerToken, ctx.company)
  const page = await open('ketoan')
  await goScreen(page, 'trade', 'Sales')
  await button(rowOf(page, adj.number), 'Sửa').click()
  const box = page.getByRole('dialog')
  await box.getByLabel('Số tiền dòng 1').fill('2.000.000')
  await button(box, 'Lưu sửa đổi').click()
  await box.locator('.msg.error').first().waitFor()   // vượt giá trị hóa đơn gốc
  await box.getByLabel('Số tiền dòng 1').fill('250.000')
  await button(box, 'Lưu sửa đổi').click()
  await visible(page, `text=Đã lưu sửa đổi ${adj.number}`)
  const now = await api(`/invoices/${adj.id}`)
  assert.deepEqual([now.number, now.status, now.lines[0].amount, now.vat], [adj.number, 'Draft', '250000', '25000'])
})

test('Dán nhiều dòng từ Excel vào hóa đơn theo số phiếu kho; hoàn tác được', async () => {
  const it = await newItem('P'), ncc = await newPartner('Supplier')
  const d = await stockDoc({ type: 'Receipt', partnerId: ncc.id, warehouseId: await warehouse('K-AVG'), lines: [{ itemId: it.id, quantity: '10', amount: '10000', counterAccountId: ctx.A('GRNI') }, { itemId: it.id, quantity: '5', amount: '6000', counterAccountId: ctx.A('GRNI') }] })
  const page = await open('ketoan')
  await goScreen(page, 'trade', 'Purchase')
  const source = page.locator('[aria-label="Dòng phiếu kho"]').first()
  await source.fill(d.number); await visible(page, `.item-list [role=option]:has-text("${d.number}")`); await source.press('Escape')
  await paste(page, `Số phiếu/dòng\tSố lượng\tĐơn giá\tThuế suất %\n${d.number}/1\t10\t1100\t8\n${d.number}/9\t5\t1200\t8`)
  const box = page.getByRole('dialog')
  assert.ok(await box.getByRole('button', { name: 'Thêm 2 dòng' }).isDisabled(), 'phiếu không có dòng 9')
  await page.getByLabel('Bảng dán từ Excel').fill(`Số phiếu/dòng\tSố lượng\tĐơn giá\tThuế suất %\n${d.number}/1\t10\t1100\t8\n${d.number}/2\t5\t1200\t10`)
  await box.getByRole('button', { name: 'Thêm 2 dòng' }).click()
  await page.waitForFunction(() => document.querySelectorAll('[aria-label="Dòng phiếu kho"]').length === 2)
  const cells = name => page.locator(`[aria-label="${name}"]`).evaluateAll(els => els.map(e => e.value))
  assert.deepEqual([await cells('Số lượng'), await cells('Đơn giá'), await cells('Thuế suất')], [['10', '5'], ['1.100', '1.200'], ['8', '10']])
  await page.getByRole('button', { name: 'Hoàn tác dán 2 dòng' }).click()
  await page.waitForFunction(() => document.querySelectorAll('[aria-label="Dòng phiếu kho"]').length === 1)
})

test('Phiếu thu: dán hai dòng theo số chứng từ công nợ; lập lại phiếu giống hệt thì được nhắc', async () => {
  const kh = await newPartner('Customer'), numbers = []
  for (const amount of ['300000', '450000']) numbers.push((await api(`/vouchers/${(await postedJournal(`Bán chịu ${kh.code}`, [{ accountId: ctx.A('AR'), side: 'D', amount, partnerId: kh.id }, { accountId: ctx.A('REV'), side: 'C', amount }])).id}`)).number)
  const page = await open('ketoan')
  const fill = async () => {
    await goScreen(page, 'home'); await goScreen(page, 'cash')
    await labelled(page, 'Loại chứng từ').locator('select').selectOption('CR')
    await labelled(page, 'Nghiệp vụ').locator('select').selectOption('CUSTOMER_RECEIPT')
    await pick(labelled(page, 'Quỹ'), ctx.A('CASH'))
    await pick(labelled(page, 'Đối tượng'), kh.id)
    await labelled(page, 'Diễn giải').locator('input').fill(`Thu tiền ${kh.code}`)
    await page.waitForFunction(n => [...document.querySelectorAll('[aria-label="Chứng từ công nợ"] option')].some(o => o.textContent.includes(n)), numbers[1])
    await paste(page, `Số tiền\tThanh toán cho chứng từ\n100000\t${numbers[0]}\n200000\t${numbers[1]}`)
    await page.getByRole('dialog').getByRole('button', { name: 'Thêm 2 dòng' }).click()
    await page.waitForFunction(() => document.querySelectorAll('[aria-label="Chứng từ công nợ"]').length === 2)
    await page.locator('.toolbar button.primary').first().click()
  }
  await fill()
  await visible(page, 'text=/Đã tạo Phiếu thu/')
  await fill()
  const ask = page.getByRole('dialog')
  await ask.getByText('Có thể đã nhập chứng từ này').first().waitFor()
  await button(ask, 'Xem lại').click(); await ask.waitFor({ state: 'detached' })
  const mine = async () => (await api(`/vouchers?${new URLSearchParams({ accountId: ctx.A('CASH'), from: isoToday(), take: '200' })}`)).items.filter(v => v.description === `Thu tiền ${kh.code}`).length
  assert.equal(await mine(), 1, 'bấm Xem lại thì chưa lưu')
  await page.locator('.toolbar button.primary').first().click()
  await button(page.getByRole('dialog'), 'Vẫn lưu').click()
  await visible(page, 'text=/Đã tạo Phiếu thu/')
  assert.equal(await mine(), 2)
})

test('Năm đã khóa: người khác người chốt phát hành bộ báo cáo, Excel đúng số đã chốt, năm sau nhận đúng số dư, mở lại kỳ phải xác nhận; duyệt tờ khai thì khóa phụ lục phân bổ', { timeout: 240_000 }, async () => {
  const code = `PH${Date.now().toString(36).slice(-5)}`.toUpperCase(), PW = 'E2e-Phat-Hanh-1', chot = `chot${code}`.toLowerCase(), ky = `ky${code}`.toLowerCase()
  const admin = await ctx.login('admin')
  const regimeVersionId = (await call('POST', '/admin/regime-versions', { regimeCode: 'TT99', regimeName: 'Chế độ kế toán doanh nghiệp', versionCode: code, effectiveFrom: '2025-01-01', effectiveTo: null, sources: [{ ruleGroup: 'BCTC', documentNo: 'TT99', issuedDate: null, article: null, url: null }] }, admin)).id
  const company = (await call('POST', '/admin/companies', { code, name: 'Công ty thử phát hành', taxCode: null, functionalCurrency: 'VND', regimeVersionId }, admin)).id
  for (const userName of [chot, ky]) {
    const userId = await addUser(admin, userName, userName, PW)
    for (const roleCode of ['ADMIN', 'CHIEF_ACCOUNTANT']) await call('POST', '/admin/grants', { userId, companyId: company, roleCode }, admin)
  }
  const token = async userName => (await call('POST', '/auth/login', { userName, password: PW })).token
  const [t1, t2] = [await token(chot), await token(ky)], one = (m, p, b) => call(m, p, b, t1, company), two = (m, p, b) => call(m, p, b, t2, company)
  const year = { fromDate: '2025-01-01', toDate: '2025-12-31' }
  await one('POST', '/fiscal-years', { code: '2025', startDate: year.fromDate, endDate: year.toDate })
  const account = async (accountCode, name, cashKind) => (await one('POST', '/accounts', { code: accountCode, name, parentCode: null, isPostable: true, requiresPartner: false, balanceDisplay: 'Net', openItemNature: 'None', cashKind, negativeBalancePolicy: 'None' })).id
  const cash = await account('1TIEN', 'Tiền', 'Cash'), capital = await account('4VON', 'Vốn', 'None')
  let gop = await one('POST', '/vouchers', { voucherType: 'GJ', voucherDate: '2025-06-30', postingDate: '2025-06-30', description: 'Góp vốn (thử)', lines: [{ accountId: cash, side: 'D', amount: '1234567890' }, { accountId: capital, side: 'C', amount: '1234567890' }] })
  gop = await one('GET', `/vouchers/${gop.id}`)
  for (const [step, by] of [['submit', one], ['approve', two], ['post', two]]) gop = await by('POST', `/vouchers/${gop.id}/${step}?rowVersion=${gop.rowVersion}`, {})
  const items = []
  for (const form of ['B01-DN', 'B02-DN', 'B03-DN', 'B09-DN']) {
    const { id } = await one('POST', '/report-definitions', { code: form, name: `Mẫu ${form}`, category: 'Kiểm thử', legalReference: null, lines: [{ code: '10', name: 'Tiền', formula: form === 'B09-DN' ? 'BAL_D(1*) | OPEN_D(1*)' : 'BAL_D(1*)', indent: 0, bold: false, note: null }, { code: '20', name: 'Vốn', formula: form === 'B09-DN' ? 'BAL_C(4*) | OPEN_C(4*)' : 'BAL_C(4*)', indent: 0, bold: false, note: null }],
      checks: [], columns: form === 'B09-DN' ? ['Số cuối năm', 'Số đầu năm'] : [] })
    await two('POST', `/report-definitions/${id}/verify`, { note: 'Đã đối chiếu (thử)' })
    items.push({ definitionId: id })
  }
  const note = await one('POST', '/report-narratives', { input: { ...year, section: 'I', title: 'Đặc điểm hoạt động', content: 'Lời thuyết minh' }, rowVersion: null })
  await two('POST', `/report-narratives/${note.id}/approve`, { rowVersion: note.rowVersion })
  for (const p of await two('GET', '/periods')) {
    const list = await two('GET', `/periods/${p.id}/close-checklist`)
    await two('POST', `/periods/${p.id}/lock`, { confirmations: list.items.filter(i => i.severity === 'Confirm').map(i => ({ code: i.code, reason: 'Dữ liệu thử' })), fingerprint: list.fingerprint })
  }
  for (const i of items) i.expectedHash = (await one('POST', '/report-runs', { definitionId: i.definitionId, ...year, compareFrom: null, compareTo: null })).resultHash
  const plan = await one('POST', '/report-runs/package-plan', { definitionIds: items.map(i => i.definitionId), ...year })
  await one('POST', '/report-runs/snapshots/package', { items, ...year, compareFrom: null, compareTo: null, note: 'Bộ năm', expectedNarrativesHash: plan.narrativesHash })

  const enter = async user => {
    const page = await browser.newPage(), log = []
    opened.push({ page, log }); page.on('console', m => log.push(m.text())); page.on('pageerror', e => log.push(e.message)); await answerConfirms(page)
    await page.goto(WEB + '/'); await page.getByLabel('Tên đăng nhập').fill(user); await page.getByLabel('Mật khẩu').fill(PW); await button(page, 'Đăng nhập').click()
    await page.locator(`button:has-text("${code}"), .quick-add-btn`).first().waitFor()
    if (!await page.locator('.quick-add-btn').count()) await page.locator('button', { hasText: code }).first().click()
    await visible(page, '.quick-add-btn'); return page
  }
  const packs = async page => { await goScreen(page, 'reports'); await button(page, 'Kết quả đã chốt').click(); await page.locator('details', { hasText: 'Bộ ' }).first().locator('summary').first().click(); await button(page, 'Phát hành chính thức…').click(); return page.getByRole('group', { name: 'Phát hành bộ báo cáo' }) }
  let panel = await packs(await enter(chot))
  await panel.getByText('Chưa phát hành được').waitFor()
  assert.match(await panel.innerText(), /người chốt/i)
  assert.equal(await button(panel, 'Phát hành chính thức').count(), 0)
  const page = await enter(ky)
  panel = await packs(page)
  assert.ok(await button(panel, 'Phát hành chính thức').isDisabled(), 'còn điểm phải giải trình')
  await panel.getByLabel(/^Giải trình/).fill('Năm đầu dùng phần mềm (thử)')
  await button(panel, 'Phát hành chính thức').click()
  await visible(page, 'text=Đã phát hành bộ báo cáo lần 1')
  await visible(page, 'text=Đã phát hành lần 1')

  // Excel của từng mẫu trong bộ đã phát hành: đọc lại tệp vừa tải, từng ô số phải bằng số trong bản chốt.
  const snapshots = await one('GET', '/report-runs/snapshots')
  assert.equal(snapshots.length, 4)
  for (const s of snapshots) {
    const { run } = await one('GET', `/report-runs/snapshots/${s.id}`)
    await page.locator('tbody tr', { hasText: `${s.definitionCode} v` }).getByRole('button', { name: 'Xem', exact: true }).click()
    await page.locator('p', { hasText: `(${s.definitionCode} v` }).waitFor()
    const sheet = await readXlsx(new Uint8Array(readFileSync(await (await saveDownload(page, button(page, 'Xuất Excel').last(), `phat-hanh-${s.definitionCode}`)).path())))
    for (const l of run.lines) {
      const row = sheet.find(r => r[0]?.trim() === l.name && r[1] === l.code), want = run.columns?.length ? l.values : [l.value]
      assert.ok(row, `${s.definitionCode}: thiếu dòng ${l.code} trong tệp Excel`)
      assert.deepEqual(row.slice(3, 3 + want.length).map(Number), want.map(Number), `${s.definitionCode}, dòng ${l.code}`)
      assert.equal(Number(want[0]), 1234567890)
    }
  }
  // Chuyển năm: số đầu năm 2026 là đúng số cuối năm đã phát hành.
  await one('POST', '/fiscal-years', { code: '2026', startDate: '2026-01-01', endDate: '2026-12-31' })
  const next = await one('POST', '/report-runs', { definitionId: items[3].definitionId, fromDate: '2026-01-01', toDate: '2026-01-31', compareFrom: null, compareTo: null })
  assert.deepEqual(next.lines.map(l => l.values.map(Number)), [[1234567890, 1234567890], [1234567890, 1234567890]])

  await goScreen(page, 'periods')
  await page.locator('tbody tr', { hasText: '2025' }).filter({ has: button(page, 'Mở lại') }).last().getByRole('button', { name: 'Mở lại' }).click()
  const why = page.getByRole('dialog'); await why.locator('input, textarea').first().fill('Sót chứng từ (thử)'); await why.locator('footer button').last().click()
  await page.getByText(/đã có báo cáo phát hành\?/).first().waitFor()
  await button(page.getByRole('dialog').last(), 'Vẫn mở lại').click()
  await visible(page, 'text=/Đã mở lại kỳ/')
  assert.equal((await one('GET', '/report-runs/packages'))[0].issue.inForce, true)

  // Phụ lục phân bổ 03-8: khai trên màn TNDN, hồ sơ duyệt xong thì bản đã khóa không đổi theo dữ liệu khai thêm.
  await goScreen(page, 'tax'); await button(page, 'Bảng tính TNDN').click()
  await labelled(page, 'Năm').locator('select').selectOption('2025')
  const unit = async (name, province, cost) => {
    await button(page, 'Khai đơn vị…').click(); const box = page.getByRole('dialog')
    await box.getByLabel('Tên đơn vị, địa điểm').fill(name); await box.getByLabel('Tỉnh, thành phố').fill(province); await box.getByLabel('Chi phí trong năm').fill(cost)
    await button(box, 'Lưu').click(); await box.waitFor({ state: 'detached' })
  }
  await unit('Trụ sở chính', 'Đà Nẵng', '600.000.000'); await unit('Nhà máy', 'Quảng Ngãi', '400.000.000')
  await page.getByRole('region', { name: 'Phân bổ thuế' }).locator('tbody tr').nth(1).waitFor()
  let d = await one('POST', '/tax/dossiers', { formKey: '03/TNDN@TT80', periodFrom: year.fromDate, periodTo: year.toDate })
  d = await one('PUT', `/tax/dossiers/${d.head.id}`, { rowVersion: d.head.rowVersion, entries: d.lines.filter(l => l.error && l.canEdit).map(l => ({ code: l.code, amount: l.code === 'A1' ? '100000000' : '0', reason: 'Số thử' })) })
  for (const step of ['review', 'approve']) d = await two('POST', `/tax/dossiers/${d.head.id}/${step}`, { rowVersion: d.head.rowVersion })
  await unit('Địa điểm khai sau', 'Quảng Nam', '1.000.000')
  await button(page, 'Hồ sơ khai thuế').click()
  await labelled(page, 'Năm của kỳ tính thuế').locator('select').selectOption('2025')
  await page.locator('tr', { hasText: '03/TNDN' }).getByRole('button', { name: 'Mở' }).first().click()
  const apx = page.getByRole('region', { name: 'Phụ lục', exact: true })
  await apx.getByRole('button', { name: '03-8/TNDN' }).click()
  await apx.getByText('Đã khóa cùng tờ khai chính').waitFor()
  await apx.locator('td', { hasText: 'Nhà máy' }).first().waitFor()
  assert.equal(await apx.locator('td', { hasText: 'Địa điểm khai sau' }).count(), 0)
})
