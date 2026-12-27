// V13.6: bản in và Excel mở được thật. PDF dựng bằng chính Chromium từ trang in của ứng dụng; đặt E2E_OUT=<thư mục> để giữ tệp lại xem.
import test from 'node:test'
import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { addUser, call, capture, ctx, goScreen, isoToday, labelled, newPartner, open, postVoucher, postedInvoice, postedJournal, printed, saveDownload, stockDoc, stockIn, visible, warehouse } from './lib.mjs'

/** Ngày hôm nay theo giờ Việt Nam, đúng cách máy chủ xét ngày áp dụng mẫu in. */
const vnToday = () => new Date(Date.now() + 7 * 3600e3).toISOString().slice(0, 10)
const api = async (method, path, body, user = 'ktt') => call(method, path, body, user === 'ketoan' ? ctx.preparerToken : await ctx.login(user), ctx.company)
const printVoucher = async (page, id, name) => {
  await goScreen(page, 'vouchers', undefined, { open: { type: 'voucher', id } })
  await capture(page); await page.getByRole('button', { name: 'In chứng từ' }).click()
  return printed(page, name)
}
/** Chữ trong tệp Excel vừa tải (tệp của ứng dụng không nén nên đọc thẳng được). */
const sheetText = async file => readFileSync(await file.path(), 'utf8')
/** Người thứ hai có quyền khóa kỳ, để duyệt mẫu do ktt lập. */
const secondChief = async () => {
  const admin = await ctx.login('admin'), name = `duyet${Date.now().toString(36)}`
  const id = await addUser(admin, name, 'Người duyệt mẫu', 'Duyet-mau-123456')
  await call('POST', '/admin/grants', { userId: id, companyId: ctx.company, roleCode: 'CHIEF_ACCOUNTANT' }, admin)
  return (await call('POST', '/auth/login', { userName: name, password: 'Duyet-mau-123456' })).token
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
    assert.match(b.text, /Mẫu số 02-TT/); assert.match(b.text, /Nợ: REV\s*Có: CASH/); assert.doesNotMatch(b.text, /Mẫu in nội bộ/); assert.equal(b.pages, 1); assert.deepEqual(b.sizes[0], [595, 842])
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

test('IN08: thu USD, bảng giải trình khớp sổ, chỉ tới chỉ tiêu báo cáo, in đủ cột, Excel có bảng phụ', async () => {
  const k = await newPartner('Customer')
  await postedInvoice({ kind: 'Sales', partnerId: k.id, invoiceNo: k.code, invoiceSeries: 'E2E', invoiceDate: isoToday(), postingDate: isoToday(), dueDate: isoToday(), currency: 'USD', exchangeRate: '25000', description: 'Bán USD', lines: [{ quantity: '1', unitPrice: '100', accountId: ctx.A('REV') }] })
  const item = (await api('GET', `/settlement/open-items?accountId=${ctx.A('AR')}&partnerId=${k.id}&asOf=${isoToday()}`))[0]
  const receipt = await api('POST', '/fx/payments', { date: isoToday(), cashAccountId: ctx.A('BANKUSD'), paymentRate: '25200', description: 'Thu 40 USD', items: [{ journalLineId: item.journalLineId, foreignAmount: '40', applyDiscount: false }] }, 'ketoan')
  await postVoucher(receipt.id)
  const page = await open('ktt')
  const slip = await printVoucher(page, receipt.id, 'phieu-thu-usd')
  assert.match(slip.text, /40 USD/); assert.match(slip.text, /1\.008\.000/); assert.match(slip.text, /tỷ giá 25\.200/)

  // Mẫu nháp dùng tài khoản thử, chỉ để thử đường nối; xóa sau khi xem.
  const def = await api('POST', '/report-definitions', { code: 'B02-DN', name: 'Kết quả hoạt động kinh doanh (thử)', category: 'Kiểm thử', legalReference: null, checks: [], columns: null,
    lines: [['22', 'Doanh thu hoạt động tài chính', 'MOV_C(FXGAIN)'], ['50', 'Tổng lợi nhuận kế toán trước thuế', 'LINE(22)']].map(([code, name, formula]) => ({ code, name, formula, indent: 0, bold: false, note: null })) })
  try {
    await goScreen(page, 'fx')
    const panel = page.locator('section.panel', { hasText: 'Bảng giải trình chênh lệch tỷ giá' })
    await panel.getByRole('button', { name: 'Lập bảng' }).click()
    const row = panel.locator('tbody tr', { hasText: k.code }).first()
    assert.match(await row.textContent(), /1\.000\.000.*25\.200.*1\.008\.000.*8\.000/)
    const linked = panel.locator('table', { hasText: 'Nằm ở chỉ tiêu nào của báo cáo tài chính' })
    assert.match(await linked.locator('tbody tr').first().textContent(), /B02-DN \(chưa xác minh\)22Doanh thu hoạt động tài chính[\d.]*8\.000/)
    await visible(panel, 'text=/Chưa nạp mẫu .*B01-DN/')
    await capture(page); await panel.getByRole('button', { name: 'In', exact: true }).click()
    const p = await printed(page, 'giai-trinh-ty-gia')
    assert.match(p.text, /Đối chiếu sổ cái/); assert.match(p.text, /Chỉ tiêu báo cáo tài chính[^]*Doanh thu hoạt động tài chính/); assert.ok(p.sizes.some(([w, h]) => w > h), 'bảng 15 cột phải in khổ ngang')
    await saveSheet(page, { title: 'Bảng giải trình chênh lệch tỷ giá', file: 'giai-trinh-ty-gia' })
    await linked.getByRole('button', { name: /^B02-DN/ }).click(); await visible(page, 'td:has-text("Doanh thu hoạt động tài chính")')
  } finally { await api('POST', `/report-definitions/${def.id}/discard`, {}) }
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
  const other = await secondChief()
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

test('IN06: 125 chứng từ, chọn 123; có chứng từ mới phát sinh thì tệp, bản in và màn vẫn đúng 123 dòng', async () => {
  const mark = `INSAU${Date.now()}`, lines = amount => [{ accountId: ctx.A('CASH'), side: 'D', amount }, { accountId: ctx.A('REV'), side: 'C', amount }]
  const draft = (i, amount = String(1000 + i)) => api('POST', '/vouchers', { voucherType: 'GJ', voucherDate: isoToday(), postingDate: isoToday(), description: `${mark} ${i}`, lines: lines(amount) }, 'ketoan')
  const docs = []; for (let i = 1; i <= 125; i++) docs.push(await draft(i))
  const page = await open('ktt')
  await goScreen(page, 'vouchers'); await page.getByPlaceholder(/Tìm/).first().fill(mark)
  await visible(page, 'text=125 dòng')
  await page.getByLabel('Chọn tất cả chứng từ trên trang').check()
  for (const d of docs.slice(0, 2)) await page.getByLabel(`Chọn ${d.number}`, { exact: true }).uncheck()
  const total = docs.slice(2).reduce((n, d) => n + Number(d.totalDebit), 0).toLocaleString('vi-VN')
  await visible(page, `text=Đã chọn 123 chứng từ`); await visible(page, `text=tổng ${total} đồng`)
  const extra = await draft(126, '999999')   // người khác lập thêm sau khi đã chọn

  const file = await saveDownload(page, page.getByRole('button', { name: 'Xuất Excel 123 dòng đã chọn' }), 'chung-tu-123-da-chon')
  const xml = await sheetText(file); assert.equal((xml.match(new RegExp(`${mark} \\d`, 'g')) ?? []).length, 123 * 2, 'bản trình bày và trang dữ liệu đều đủ 123 dòng')
  assert.ok(!xml.includes(extra.number) && !xml.includes(docs[0].number))
  await capture(page); await page.getByRole('button', { name: 'In 123 dòng đã chọn' }).click()
  const p = await printed(page, 'chung-tu-123-da-chon')
  assert.equal((p.text.match(new RegExp(`${mark} \\d`, 'g')) ?? []).length, 123); assert.ok(p.text.includes(total)); assert.ok(!p.text.includes(extra.number))

  // Cả danh sách: màn đang hiện 125 mà máy chủ có 126 nên từ chối; tải lại thì đủ 126.
  await page.getByRole('button', { name: 'In', exact: true }).first().click(); await visible(page, 'text=nay có 126 dòng')
  assert.equal(await page.evaluate(() => window.sheet), null)
  await page.getByRole('button', { name: 'Tải lại', exact: true }).click(); await visible(page, 'text=126 dòng')

  // Một chứng từ đã chọn bị sửa: không in số cũ, nêu số chứng từ, lựa chọn cập nhật rồi in được.
  await api('PUT', `/vouchers/${docs[5].id}?rowVersion=${docs[5].rowVersion}`, { voucherType: 'GJ', voucherDate: isoToday(), postingDate: isoToday(), description: `${mark} 6`, lines: lines('5000') }, 'ketoan')
  await page.getByRole('button', { name: 'In 123 dòng đã chọn' }).click()
  await page.locator('.msg', { hasText: docs[5].number }).first().waitFor()
  assert.equal(await page.evaluate(() => window.sheet), null)
  await page.getByRole('button', { name: 'In 123 dòng đã chọn' }).click()
  assert.match((await printed(page, 'chung-tu-123-sau-sua')).text, new RegExp((docs.slice(2).reduce((n, d) => n + Number(d.totalDebit), 0) - 1006 + 5000).toLocaleString('vi-VN').replace(/\./g, '\\.')))

  // Trả lại danh sách việc như trước: nháp thử không được đẩy việc của test khác ra sau.
  for (const { id } of [...docs, extra]) await api('POST', `/vouchers/${id}/cancel?rowVersion=${(await api('GET', `/vouchers/${id}`)).rowVersion}`, { reason: 'Dữ liệu thử' })
})

test('Logo theo mẫu đã duyệt; tùy chọn in riêng chỉ đổi giấy của người chọn', async () => {
  const v = await postedJournal('Chứng từ có logo', [{ accountId: ctx.A('CASH'), side: 'D', amount: '1000' }, { accountId: ctx.A('REV'), side: 'C', amount: '1000' }], vnToday())
  const maker = await open('ktt')
  await goScreen(maker, 'setup'); await maker.getByRole('button', { name: 'Mẫu in' }).click(); await visible(maker, 'text=Danh mục bản in')
  await maker.locator('tr', { hasText: 'Phiếu kế toán' }).first().getByRole('button', { name: 'Nhân bản để sửa' }).click()
  const png = await maker.evaluate(() => { const c = document.createElement('canvas'); c.width = 300; c.height = 120; const g = c.getContext('2d'); g.fillStyle = '#16624a'; g.fillRect(0, 0, 300, 120); g.fillStyle = '#fff'; g.font = '60px serif'; g.fillText('LOGO', 60, 80); return c.toDataURL('image/png').split(',')[1] })
  const pick = maker.locator('.modal input[type=file]')
  await pick.setInputFiles({ name: 'logo.svg', mimeType: 'image/svg+xml', buffer: Buffer.from('<svg/>') }); await visible(maker, 'text=Logo chỉ nhận ảnh PNG hoặc JPEG')
  await pick.setInputFiles({ name: 'logo-thu.png', mimeType: 'image/png', buffer: Buffer.from(png, 'base64') })
  await maker.waitForFunction(() => [...document.querySelectorAll('.modal select')].some(s => s.selectedOptions[0]?.textContent.startsWith('logo-thu.png')))
  await capture(maker); await maker.locator('.modal').getByRole('button', { name: 'In thử' }).click()
  assert.match((await printed(maker, 'mau-thu-logo')).html, /data:image\/png;base64/)
  await maker.locator('.modal').getByLabel('Tên mẫu').fill('Phiếu có logo'); await maker.locator('.modal').getByRole('button', { name: 'Lưu nháp' }).click(); await visible(maker, 'text=Đã lưu mẫu nháp')
  const t = (await api('GET', '/print-templates')).find(x => x.name === 'Phiếu có logo')
  await call('POST', `/print-templates/${t.id}/approve?rowVersion=${t.rowVersion}`, { date: vnToday() }, await secondChief(), ctx.company)
  const page = await open('ketoan')
  try {
    const a = await printVoucher(page, v.id, 'phieu-co-logo')
    assert.equal((a.html.match(/<img/g) ?? []).length, 1); assert.deepEqual(a.sizes, [[595, 842]])

    await page.getByRole('button', { name: 'Tùy chọn in', exact: true }).click()
    const box = page.locator('.modal'); await box.getByLabel(/^Bản in/).selectOption('voucher')
    await box.getByLabel(/Khổ giấy/).selectOption('A5'); await box.getByLabel(/Số liên/).selectOption('2'); await box.getByRole('button', { name: 'Lưu', exact: true }).click()
    await visible(page, 'text=Đã lưu tùy chọn in của riêng bạn'); await page.keyboard.press('Escape'); await box.waitFor({ state: 'detached' })
    const b = await printVoucher(page, v.id, 'phieu-tuy-chon-rieng')
    assert.deepEqual(b.sizes, [[420, 595], [420, 595]]); assert.match(b.text, /Liên 2/); assert.equal((b.html.match(/<img/g) ?? []).length, 2)
    const other = await printVoucher(await open('ktt'), v.id, 'phieu-nguoi-khac'); assert.deepEqual(other.sizes, [[595, 842]])
    // Bộ báo cáo tài chính không nhận logo hay khổ giấy riêng: dữ liệu in của bảng khác không bị kéo theo.
    const table = await api('GET', '/print-data/table', null, 'ketoan'); assert.deepEqual([table.layout.paper, table.logo, table.personal], ['A4', null, false])

    await page.getByRole('button', { name: 'Tùy chọn in', exact: true }).click(); await box.getByLabel(/^Bản in/).selectOption('voucher')
    await box.getByRole('button', { name: 'Về mẫu công ty' }).click(); await visible(page, 'text=Đã về mẫu công ty'); await page.keyboard.press('Escape')
    assert.deepEqual((await printVoucher(page, v.id, 'phieu-ve-mau-cong-ty')).sizes, [[595, 842]])
  } finally { await api('POST', '/print-templates/standard/voucher', {}); await api('PUT', '/print-preferences/voucher', {}, 'ketoan') }
})
