// Bộ lọc thông minh ở các danh sách nhập liệu (lọc ở máy chủ, theo ngày, theo nhóm) và cấu trúc nhóm vật tư, tài sản, đối tượng.
import assert from 'node:assert/strict'
import { mkdirSync } from 'node:fs'
import path from 'node:path'
import { test } from 'node:test'
import { addDays, call, ctx, goScreen, isoToday, labelled, monthStart, newPartner, open, visible } from './lib.mjs'

const send = (method, url, body) => call(method, url, body, ctx.preparerToken, ctx.company)
const chief = async (method, url, body) => call(method, url, body, await ctx.login('ktt'), ctx.company)
const shot = async (page, name) => { if (process.env.E2E_OUT) { mkdirSync(process.env.E2E_OUT, { recursive: true }); await page.screenshot({ path: path.join(process.env.E2E_OUT, `${name}.png`) }) } }
const tag = p => `${p}${Date.now().toString(36).slice(-6)}`.toUpperCase()
const oldDay = addDays(monthStart(), -10)   // tháng trước: ngoài khoảng ngày mặc định (tháng này) của danh sách
/** Người nào trong hai người thử có quyền quản lý danh mục thì dùng người đó. */
const makeGroup = body => send('POST', '/groups', body).catch(() => chief('POST', '/groups', body))
const addMembers = (id, entityIds) => send('POST', `/groups/by-id/${id}/members`, { entityIds }).catch(() => chief('POST', `/groups/by-id/${id}/members`, { entityIds }))
const bar = (page, label) => page.locator(`.smart-filter[aria-label="${label}"]`)

test('Hóa đơn: tìm không dấu trên toàn bộ sổ, lọc nhóm khách hàng, hóa đơn cũ mở bằng "Mọi ngày"', { timeout: 120_000 }, async () => {
  const near = await newPartner('Customer', { name: 'Công ty Gỗ Đà Nẵng' }), far = await newPartner('Customer', { name: 'Khách miền xa' })
  const group = await makeGroup({ domain: 'Partner', code: tag('KV'), name: 'Khu vực miền Trung' }); await addMembers(group.id, [near.id])
  const bill = (partnerId, day, no) => send('POST', '/invoices', { kind: 'Sales', partnerId, invoiceSeries: 'LOC', invoiceNo: no, invoiceDate: day, postingDate: day, description: 'Bán thử bộ lọc', lines: [{ quantity: '1', unitPrice: '7777000', accountId: ctx.A('REV'), description: 'Dịch vụ', vatRate: '0' }] })
  const [now, other, old] = [await bill(near.id, isoToday(), tag('N')), await bill(far.id, isoToday(), tag('X')), await bill(near.id, oldDay, tag('C'))]
  const page = await open('ketoan'); await goScreen(page, 'trade', 'Sales')
  const row = i => page.locator('table.grid tbody tr', { hasText: i.number })
  await row(now).waitFor(); await row(other).waitFor()
  assert.equal(await row(old).count(), 0, 'mở ra là tháng này')
  await page.getByRole('searchbox').fill('go da nang'); await row(other).waitFor({ state: 'detached' }); await row(now).waitFor()
  await page.getByLabel('Từ ngày').first().fill(''); await page.getByLabel('Đến ngày').first().fill('')
  await row(old).waitFor()
  await page.getByRole('searchbox').fill(''); await row(other).waitFor()
  await page.getByLabel('Lọc theo nhóm khách hàng').selectOption(group.id)
  await row(other).waitFor({ state: 'detached' }); await row(old).waitFor(); await row(now).waitFor()
  await shot(page, 'loc-hoa-don')
  await page.getByRole('button', { name: 'Xóa lọc' }).click(); await row(other).waitFor()
  await page.close()
})

test('Đơn hàng, phiếu kho, lệnh thanh toán, hợp đồng và các danh sách khác đều có ô tìm', { timeout: 180_000 }, async () => {
  const page = await open('ketoan')
  const wanted = [['orders', 'Purchase', ['Đơn hàng']], ['stock', undefined, ['Phiếu kho'], { stockTab: 'docs' }], ['bank', undefined, ['Lệnh thanh toán']], ['contracts', 'Sales', ['Hợp đồng']], ['procurement', undefined, ['Phiếu nhập chờ kiểm nghiệm', 'Nhà cung cấp', 'Chờ thanh toán']],
    ['revenue', undefined, ['Lệnh bán hàng', 'Chờ thu tiền']], ['loans', undefined, ['Khế ước vay']], ['stock', undefined, ['Bảng phân bổ chi phí mua'], { stockTab: 'landed' }], ['discounts', 'Sales', ['Thỏa thuận chiết khấu']], ['services', 'Sales', ['Biên bản nghiệm thu']],
    ['production', undefined, ['Lệnh sản xuất']], ['assetcycle', undefined, ['Đề nghị mua sắm', 'Tài sản đang dùng']], ['einvoice', 'Sales', ['Hóa đơn điện tử']]]
  for (const [screen, kind, labels, intent] of wanted) {
    await goScreen(page, screen, kind, intent)
    for (const l of labels) await bar(page, l).waitFor({ timeout: 15_000 }).catch(() => assert.fail(`${screen}: thiếu bộ lọc ${l}`))
  }
  await page.close()
})

test('Nhóm vật tư: cây thu gọn, tìm không dấu, thêm hàng loạt, mặc định kế thừa điền sẵn khi thêm vật tư', { timeout: 150_000 }, async () => {
  const [root, kid] = [tag('NV'), tag('GO')], stock = (await send('GET', '/items')).find(i => i.inventoryAccountId).inventoryAccountId
  const parent = await makeGroup({ domain: 'Item', code: root, name: 'Nguyên vật liệu thử', item: { unit: 'tấn', inventoryAccountId: stock } })
  await makeGroup({ domain: 'Item', code: kid, name: 'Gỗ keo thử', parentId: parent.id, defaultVatRate: '8' })
  const page = await open('ktt'); await goScreen(page, 'groups')
  await page.getByRole('button', { name: 'Vật tư, hàng hóa' }).click()
  const node = code => page.getByRole('button', { name: new RegExp(`^${code} – `) })
  await node(kid).waitFor()
  await page.getByRole('button', { name: `Thu gọn nhóm ${root}` }).click(); await node(kid).waitFor({ state: 'detached' })
  await page.getByLabel('Tìm nhóm').fill('go keo thu'); await node(kid).waitFor(); await node(root).waitFor()
  await node(kid).click()
  await visible(page, `text=(theo ${root})`)
  await page.getByRole('button', { name: `Sửa nhóm ${root}` }).count()
  await page.getByRole('button', { name: 'Thêm thành viên' }).click()
  const box = page.locator('.modal'); await box.getByRole('button', { name: /^Chọn cả \d+ mục đang lọc/ }).click()
  await box.getByRole('button', { name: /^Thêm \d+$/ }).click(); await visible(page, 'text=/Đã thêm \\d+ thành viên/')
  await page.locator('input[aria-label="Chọn mọi thành viên trực tiếp đang hiện"]').check()
  await shot(page, 'nhom-vat-tu')
  await page.getByRole('button', { name: /^Bỏ \d+ mục đã chọn khỏi nhóm$/ }).click(); await visible(page, 'text=Chưa có thành viên.')
  // Nhóm cha không được chọn chính nhánh của nó.
  await page.getByLabel('Tìm nhóm').fill(''); await node(root).click(); await page.getByRole('button', { name: `Sửa nhóm ${root}` }).click()
  const parents = await box.locator('label', { hasText: 'Nhóm cha' }).locator('option').allInnerTexts()
  assert.ok(!parents.some(t => t.includes(kid) || t.includes(root)))
  await shot(page, 'nhom-vat-tu-mac-dinh')
  await box.getByRole('button', { name: 'Đóng', exact: true }).last().click()

  await goScreen(page, 'items')
  const pick = page.getByLabel('Nhóm vật tư mới'); await pick.locator('option', { hasText: kid }).waitFor({ state: 'attached' })
  await pick.selectOption({ label: await pick.locator('option', { hasText: kid }).textContent() })
  const form = page.locator('.form-row', { has: pick }), code = tag('VT')
  assert.equal(await form.locator('label', { hasText: 'ĐVT' }).locator('input').inputValue(), 'tấn')
  await form.locator('label', { hasText: /^Mã/ }).locator('input').fill(code); await form.locator('label', { hasText: /^Tên/ }).locator('input').fill(`Gỗ keo lô ${code}`)
  await form.getByRole('button', { name: 'Thêm vật tư' }).click()
  const similar = page.locator('.modal button.primary'); await Promise.race([visible(page, 'text=Đã thêm vật tư.'), similar.waitFor().then(() => similar.click())]); await visible(page, 'text=Đã thêm vật tư.')
  await bar(page, 'Vật tư').getByLabel('Lọc theo nhóm').selectOption(parent.id)
  await page.locator('tr', { hasText: code }).getByRole('button', { name: kid }).waitFor()
  await shot(page, 'loc-vat-tu')
  await page.close()
})

test('Tạo nhóm mới: nút luôn hiện, đang chọn một nhóm vẫn tạo được nhóm gốc và nhóm con', { timeout: 90_000 }, async () => {
  const [first, root, kid] = [tag('NA'), tag('NB'), tag('NC')]
  await makeGroup({ domain: 'Item', code: first, name: `Nhóm có sẵn ${first}` })
  const page = await open('ktt'); await goScreen(page, 'groups')
  await page.getByRole('button', { name: 'Vật tư, hàng hóa' }).click()
  const node = code => page.getByRole('button', { name: new RegExp(`^${code} – `) }), box = page.locator('.modal')
  const parentText = () => box.locator('label', { hasText: 'Nhóm cha' }).locator('option:checked').innerText()
  const save = async (code, name) => {
    await box.locator('label', { hasText: /^Mã nhóm/ }).locator('input').fill(code); await box.locator('label', { hasText: /^Tên nhóm/ }).locator('input').fill(name)
    await box.getByRole('button', { name: 'Lưu', exact: true }).click(); await visible(page, `text=Đã lưu nhóm ${code}.`)
  }
  await node(first).click()
  await page.getByRole('button', { name: 'Tạo nhóm mới', exact: true }).click()
  assert.equal(await parentText(), '— nhóm gốc —'); await shot(page, 'tao-nhom-moi'); await save(root, `Vật tư đóng gói ${root}`)
  await page.getByRole('button', { name: `Thêm nhóm con của ${root}` }).click()
  assert.ok((await parentText()).includes(root)); await save(kid, `Bao bì ${kid}`)
  await shot(page, 'nhom-moi-trong-cay')
  const tree = await send('GET', '/groups/Item'), of = code => tree.find(x => x.code === code)
  assert.equal(of(root).parentId ?? null, null); assert.equal(of(kid).parentId, of(root).id)
  await page.close()
})

test('Nhóm tài sản tách theo ba loại; nhóm CCDC không lẫn sang tab TSCĐ, không có TK hao mòn', { timeout: 120_000 }, async () => {
  const [tool, fixed] = [tag('CC'), tag('TS')]
  await makeGroup({ domain: 'Asset', code: tool, name: 'Dụng cụ cầm tay', assetKind: 'Tool' }); await makeGroup({ domain: 'Asset', code: fixed, name: 'Máy móc', assetKind: 'FixedAsset' })
  const page = await open('ktt'); await goScreen(page, 'groups')
  const node = code => page.getByRole('button', { name: new RegExp(`^${code} – `) })
  await page.getByRole('button', { name: 'Công cụ dụng cụ', exact: true }).last().click()
  await node(tool).waitFor(); assert.equal(await node(fixed).count(), 0)
  await node(tool).click(); await page.getByRole('button', { name: `Sửa nhóm ${tool}` }).click()
  assert.equal(await page.locator('.modal', { hasText: 'TK hao mòn' }).count(), 0)
  await shot(page, 'nhom-ccdc')
  await page.locator('.modal').getByRole('button', { name: 'Đóng', exact: true }).last().click()
  for (const [screen, has, not] of [['assets', fixed, tool], ['tools', tool, fixed]]) {
    await goScreen(page, screen)
    const select = page.getByLabel('Lọc theo nhóm'); await select.locator('option', { hasText: has }).waitFor({ state: 'attached' })
    assert.equal(await select.locator('option', { hasText: not }).count(), 0)
  }
  await page.close()
})

test('Nhập cây nhóm từ Excel/CSV: kiểm tra trước, rồi nhập', { timeout: 90_000 }, async () => {
  const [a, b] = [tag('XK'), tag('XA')]
  const page = await open('ktt'); await goScreen(page, 'import')
  await labelled(page, 'Loại dữ liệu').locator('select').selectOption('groups')
  await page.locator('input[type=file]').setInputFiles({ name: 'nhom.csv', mimeType: 'text/csv', buffer: Buffer.from(`Loại danh mục;Mã nhóm;Tên nhóm;Mã nhóm cha\nVật tư;${b};Dăm xuất khẩu A;${a}\nVật tư;${a};Dăm xuất khẩu;\n`) })
  await page.getByRole('button', { name: 'Kiểm tra', exact: true }).click(); await visible(page, 'text=Hợp lệ: 2 dòng')
  await page.getByRole('button', { name: 'Nhập', exact: true }).click(); await visible(page, 'text=Đã nhập 2 dòng')
  const tree = await send('GET', '/groups/Item'); assert.equal(tree.find(x => x.code === b).parentId, tree.find(x => x.code === a).id)
  await page.close()
})
