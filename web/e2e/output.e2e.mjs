// V13.6: bản in và Excel mở được thật. PDF dựng bằng chính Chromium từ trang in của ứng dụng; đặt E2E_OUT=<thư mục> để giữ tệp lại xem.
import test from 'node:test'
import assert from 'node:assert/strict'
import { addUser, call, capture, ctx, goScreen, isoToday, labelled, newPartner, open, postVoucher, postedInvoice, postedJournal, printed, saveDownload, stockDoc, stockIn, visible, warehouse } from './lib.mjs'

/** Ngày hôm nay theo giờ Việt Nam, đúng cách máy chủ xét ngày áp dụng mẫu in. */
const vnToday = () => new Date(Date.now() + 7 * 3600e3).toISOString().slice(0, 10)
const api = async (method, path, body, user = 'ktt') => call(method, path, body, user === 'ketoan' ? ctx.preparerToken : await ctx.login(user), ctx.company)
const printVoucher = async (page, id, name) => {
  await goScreen(page, 'vouchers', undefined, { open: { type: 'voucher', id } })
  await capture(page); await page.getByRole('button', { name: 'In chứng từ' }).click()
  return printed(page, name)
}
const saveSheet = (page, name) => saveDownload(page, page.locator('section', { hasText: name.title }).getByRole('button', { name: 'Xuất Excel' }), name.file)

test('IN01, IN02: phiếu chi in tiền thật chi; in lại giữ tên lúc ghi sổ dù đối tượng và địa chỉ công ty đã đổi', async () => {
  const s = await newPartner('Supplier', { address: '12 Đường Cũ' }), companies = await call('GET', '/admin/companies', null, await ctx.login('admin')), own = companies.find(c => c.id === ctx.company)
  const profile = async address => call('PUT', `/admin/companies/${ctx.company}`, { name: own.name, taxCode: own.taxCode, address }, await ctx.login('admin'))
  await profile('01 Địa chỉ lúc ghi sổ')
  await postedJournal('Quỹ cho phiếu chi', [{ accountId: ctx.A('CASH'), side: 'D', amount: '5000000' }, { accountId: ctx.A('REV'), side: 'C', amount: '5000000' }])
  // Trả nợ 1.000.000, được trừ 20.000: tiền chi thật là 980.000, tổng Nợ là 1.000.000.
  const v = await api('POST', '/vouchers', { voucherType: 'GJ', voucherDate: isoToday(), postingDate: isoToday(), description: 'Trả nợ có chiết khấu', attachedCount: 3, lines: [
    { accountId: ctx.A('AP'), side: 'D', amount: '1000000', partnerId: s.id }, { accountId: ctx.A('CASH'), side: 'C', amount: '980000' }, { accountId: ctx.A('REV'), side: 'C', amount: '20000' }] }, 'ketoan')
  await postVoucher(v.id)
  const d = await api('GET', `/print-data/voucher/${v.id}`)
  assert.deepEqual([d.money.inward, d.money.amount, d.attachedCount, d.factsFrozen], [false, '980000', 3, true])

  const cash = await api('POST', '/documents', { documentType: 'CP', businessEvent: 'EXPENSE', voucherDate: isoToday(), postingDate: isoToday(), description: 'Mua văn phòng phẩm', partnerId: null, mainAccountId: ctx.A('CASH'), counterpartyName: 'Người nhận thử', attachedCount: 2,
    lines: [{ amount: '1234567', counterAccountId: ctx.A('REV') }] }, 'ketoan')
  await postVoucher(cash.id)
  await profile('99 Địa chỉ mới')
  await api('PUT', `/partners/${s.id}`, { name: 'Tên đã đổi', taxCode: null, isActive: true })
  try {
    const page = await open('ketoan')
    const a = await printVoucher(page, v.id, 'phieu-ke-toan')
    assert.match(a.text, new RegExp(`Đối tượng thử ${s.code}`)); assert.doesNotMatch(a.text, /Tên đã đổi|99 Địa chỉ mới/); assert.match(a.text, /01 Địa chỉ lúc ghi sổ/)
    const b = await printVoucher(page, cash.id, 'phieu-chi')
    assert.match(b.text, /PHIẾU CHI/); assert.match(b.text, /1\.234\.567 đồng/); assert.match(b.text, /Một triệu hai trăm ba mươi bốn nghìn năm trăm sáu mươi bảy đồng/); assert.match(b.text, /Kèm theo: 2 chứng từ gốc/)
    assert.match(b.text, /Mẫu in nội bộ/); assert.equal(b.pages, 1); assert.deepEqual(b.sizes[0], [595, 842])
  } finally { await profile(own.address) }
})

test('IN01: phiếu kho in đơn giá, giá trị và người in thiếu quyền thì không thấy giá trị', async () => {
  await stockIn(ctx.item('GOKEO'), '10', '1000000')
  const out = await stockDoc({ type: 'Issue', warehouseId: await warehouse('K-AVG'), lines: [{ itemId: ctx.item('GOKEO'), quantity: '2', counterAccountId: ctx.A('REV') }] })
  const page = await open('ketoan')
  await goScreen(page, 'stock', undefined, { open: { type: 'stockDocument', id: out.id } })
  await capture(page); await page.getByRole('button', { name: 'In phiếu' }).click()
  const p = await printed(page, 'phieu-xuat-kho')
  assert.match(p.text, /PHIẾU XUẤT KHO/); assert.match(p.text, /Đơn giá/); assert.match(p.text, /Thủ kho/)
  const d = await api('GET', `/print-data/stock/${out.id}`)
  assert.ok(p.text.includes(Number(d.stockLines[0].value).toLocaleString('vi-VN')))
})

test('IN08: thu USD, bảng giải trình khớp sổ, in đủ cột, Excel có bảng phụ', async () => {
  const k = await newPartner('Customer')
  await postedInvoice({ kind: 'Sales', partnerId: k.id, invoiceNo: k.code, invoiceSeries: 'E2E', invoiceDate: isoToday(), postingDate: isoToday(), dueDate: isoToday(), currency: 'USD', exchangeRate: '25000', description: 'Bán USD', lines: [{ quantity: '1', unitPrice: '100', accountId: ctx.A('REV') }] })
  const item = (await api('GET', `/settlement/open-items?accountId=${ctx.A('AR')}&partnerId=${k.id}&asOf=${isoToday()}`))[0]
  const receipt = await api('POST', '/fx/payments', { date: isoToday(), cashAccountId: ctx.A('BANKUSD'), paymentRate: '25200', description: 'Thu 40 USD', items: [{ journalLineId: item.journalLineId, foreignAmount: '40', applyDiscount: false }] }, 'ketoan')
  await postVoucher(receipt.id)
  const page = await open('ktt')
  const slip = await printVoucher(page, receipt.id, 'phieu-thu-usd')
  assert.match(slip.text, /40 USD/); assert.match(slip.text, /1\.008\.000/); assert.match(slip.text, /tỷ giá 25\.200/)

  await goScreen(page, 'fx')
  const panel = page.locator('section.panel', { hasText: 'Bảng giải trình chênh lệch tỷ giá' })
  await panel.getByRole('button', { name: 'Lập bảng' }).click()
  const row = panel.locator('tbody tr', { hasText: k.code }).first()
  assert.match(await row.textContent(), /1\.000\.000.*25\.200.*1\.008\.000.*8\.000/)
  await capture(page); await panel.getByRole('button', { name: 'In', exact: true }).click()
  const p = await printed(page, 'giai-trinh-ty-gia')
  assert.match(p.text, /Đối chiếu sổ cái/); assert.ok(p.sizes.some(([w, h]) => w > h), 'bảng 15 cột phải in khổ ngang')
  await saveSheet(page, { title: 'Bảng giải trình chênh lệch tỷ giá', file: 'giai-trinh-ty-gia' })
})

test('Mẫu in: nhân bản, sửa, người khác duyệt; chứng từ từ ngày áp dụng in theo mẫu mới, về bản chuẩn được', async () => {
  const kind = 'Phiếu kế toán', maker = await open('ktt')
  await goScreen(maker, 'setup'); await maker.getByRole('button', { name: 'Mẫu in' }).click()
  await maker.locator('tr', { hasText: kind }).getByRole('button', { name: 'Nhân bản để sửa' }).click()
  const box = maker.getByRole('dialog')
  await labelled(box, 'Tên mẫu').locator('input').fill('Phiếu hai liên')
  await labelled(box, 'Khổ giấy').locator('select').selectOption('A5'); await labelled(box, 'Chiều giấy').locator('select').selectOption('landscape'); await labelled(box, 'Số liên').locator('select').selectOption('2')
  await labelled(box, 'Cỡ chữ').locator('input').fill('8'); await box.getByRole('button', { name: 'Lưu nháp' }).click(); await visible(maker, 'text=Cỡ chữ nội dung từ 9 đến 12 pt')
  await labelled(box, 'Cỡ chữ').locator('input').fill('9,5'); await labelled(box, 'Ghi chú chân trang').locator('input').fill('Lưu tại phòng kế toán')
  await box.getByRole('button', { name: 'Lưu nháp' }).click(); await box.waitFor({ state: 'detached' })
  await capture(maker); await maker.locator('tr', { hasText: 'Phiếu hai liên' }).last().getByRole('button', { name: 'In thử' }).click()
  assert.match((await printed(maker, 'mau-in-thu')).text, /MẪU XEM THỬ, KHÔNG PHẢI CHỨNG TỪ/)

  const row = (await api('GET', '/print-templates')).find(r => r.name === 'Phiếu hai liên')
  await assert.rejects(api('POST', `/print-templates/${row.id}/approve?rowVersion=${row.rowVersion}`, { date: vnToday() }), /SOD_VIOLATION/)
  // Người thứ hai có quyền khóa kỳ.
  const admin = await ctx.login('admin'), name = `duyet${Date.now().toString(36)}`
  const id = await addUser(admin, name, 'Người duyệt mẫu', 'Duyet-mau-123456')
  await call('POST', '/admin/grants', { userId: id, companyId: ctx.company, roleCode: 'CHIEF_ACCOUNTANT' }, admin)
  const other = (await call('POST', '/auth/login', { userName: name, password: 'Duyet-mau-123456' })).token
  await call('POST', `/print-templates/${row.id}/approve?rowVersion=${row.rowVersion}`, { date: vnToday() }, other, ctx.company)
  try {
    const v = await api('POST', '/vouchers', { voucherType: 'GJ', voucherDate: vnToday(), postingDate: vnToday(), description: 'Thử mẫu in', lines: [{ accountId: ctx.A('CASH'), side: 'D', amount: '5000' }, { accountId: ctx.A('REV'), side: 'C', amount: '5000' }] }, 'ketoan')
    const p = await printVoucher(maker, v.id, 'mau-a5-hai-lien')
    assert.match(p.text, /Liên 1[^]*Liên 2/); assert.match(p.text, /Lưu tại phòng kế toán/); assert.match(p.text, /CHƯA GHI SỔ/); assert.match(p.text, /Mẫu in nội bộ/)
    assert.deepEqual(p.sizes, [[595, 420], [595, 420]])
  } finally { await call('POST', '/print-templates/standard/voucher', {}, other, ctx.company) }
  assert.equal((await api('GET', `/print-data/table`)).layoutName, 'Bản chuẩn của phần mềm')
})

test('IN03: 1 đến 18 cột, 0 đến 500 dòng: đủ cột, đủ dòng, tổng một lần, chữ từ 9 pt, ô ký không bị cắt', async () => {
  const page = await open('ketoan')
  await page.evaluate(async () => {
    const { ExportButton } = await import('/src/common.tsx'), { createElement } = (await import('/@id/react')).default, { createRoot } = (await import('/@id/react-dom/client')).default
    const box = document.createElement('div'); box.id = 'thu-in'; document.body.append(box); const root = createRoot(box)
    window.table = (cols, n) => {
      const columns = [{ header: 'Mã' }, ...(cols > 1 ? [{ header: 'Tên, diễn giải' }] : []), ...Array.from({ length: Math.max(0, cols - 2) }, (_, i) => ({ header: `Số tiền ${i + 1}`, numeric: true }))]
      const line = i => [`DONG${i}.`, ...(cols > 1 ? [i % 7 ? `Diễn giải dòng ${i}` : 'Tên rất dài của một đối tượng để thử xuống dòng trong ô, có dấu tiếng Việt đầy đủ'] : []), ...Array.from({ length: Math.max(0, cols - 2) }, () => (i % 5 ? '1234567890123' : '-9876543210987'))]
      root.render(createElement(ExportButton, { key: `${cols}-${n}`, fileName: 'thu', sheet: 'Thử', title: `Bảng thử ${cols} cột, ${n} dòng`, columns, rows: Array.from({ length: n }, (_, i) => line(i + 1)), count: n, totals: n ? [['TONGCONG', ...Array(cols - 1).fill('')]] : [] }))
    }
  })
  for (const [cols, n] of [[1, 1], [10, 48], [11, 48], [18, 48], [6, 500], [18, 0]]) {
    await page.evaluate(([c, r]) => window.table(c, r), [cols, n]); await capture(page)
    const button = page.locator('#thu-in').getByRole('button', { name: 'In', exact: true })
    if (n === 0) { assert.equal(await button.isDisabled(), true); continue }   // không có dòng thì không in được một bảng rỗng
    await button.click()
    const p = await printed(page, `bang-${cols}-cot-${n}-dong`), parts = (p.html.match(/<table/g) ?? []).length
    assert.equal((p.text.match(/TONGCONG/g) ?? []).length, parts, 'mỗi phần cột có đúng một dòng tổng')
    assert.equal((p.text.match(/DONG\d+\./g) ?? []).length, n * parts)
    for (let i = 1; i <= cols - 2; i++) assert.ok(p.text.includes(`Số tiền ${i}`))
    assert.ok(Math.min(...[...p.html.matchAll(/--print-font: ?([\d.]+)pt/g)].map(m => +m[1])) >= 9); assert.match(p.text, /Giám đốc/)
  }
})

test('IN01: ủy nhiệm chi in tài khoản, ngân hàng hai bên, tiền bằng chữ; lệnh chưa duyệt có dòng cảnh báo', async () => {
  const s = await newPartner('Supplier')
  await api('POST', `/bank-accounts/partners/${s.id}`, { bankName: 'Ngân hàng Giả Lập', branch: null, accountNo: '000111222', accountName: 'CTY THU NGHIEM', isDefault: true })
  const o = await api('POST', '/payment-orders', { bankAccountId: ctx.A('BANK'), partnerId: s.id, amount: '12500000', requestedDate: isoToday(), description: 'Thanh toán tiền hàng thử', settleJournalLineId: null, businessEvent: 'SUPPLIER_PAYMENT' }, 'ketoan')
  const page = await open('ktt')
  await goScreen(page, 'bank', undefined, { tab: 'orders', list: { ids: [o.id] } })
  const show = async name => { await capture(page); await page.locator('tr', { hasText: o.number }).getByRole('button', { name: 'In UNC' }).click(); return printed(page, name) }
  const p = await show('uy-nhiem-chi')
  for (const x of [/ỦY NHIỆM CHI/, /CTY THU NGHIEM/, /000111222/, /12\.500\.000 đồng/, /Mười hai triệu năm trăm nghìn đồng/, /CHƯA DUYỆT, KHÔNG NỘP NGÂN HÀNG/]) assert.match(p.text, x)
  assert.equal(p.pages, 1)
})

test('IN02: đổi công ty khi bản in đang tải thì không in, không lẫn đơn vị', async () => {
  const v = await postedJournal('In rồi đổi công ty', [{ accountId: ctx.A('CASH'), side: 'D', amount: '1000' }, { accountId: ctx.A('REV'), side: 'C', amount: '1000' }])
  const page = await open('ktt')
  await goScreen(page, 'vouchers', undefined, { open: { type: 'voucher', id: v.id } }); await capture(page)
  let release; const held = new Promise(done => { release = done }), asked = page.waitForRequest(/\/print-data\/voucher\//)
  await page.route(/\/print-data\/voucher\//, async route => { await held; await route.continue().catch(() => {}) })
  await page.getByRole('button', { name: 'In chứng từ' }).click(); await asked; await visible(page, 'text=Đang chuẩn bị bản in')
  await page.evaluate(async () => { const { session } = await import('/src/api.ts'); session.setCompany('00000000-0000-0000-0000-000000000001') })
  release()
  await page.waitForFunction(() => !document.querySelector('.print-wait') || /Chưa in được/.test(document.querySelector('.print-wait').textContent))
  assert.equal(await page.evaluate(() => window.sheet), null)
})
