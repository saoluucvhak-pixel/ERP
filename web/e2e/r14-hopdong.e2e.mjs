// Rà soát đợt 14 (01/01/2027), nhóm lãi lỗ hợp đồng: kết quả đi kèm bộ lọc đã tính; đổi bộ lọc thì ẩn số cũ, giữ danh sách để nhập trọng số; truy vấn chậm, lỗi; đối chiếu chi phí trực tiếp, chung, chưa chia.
import test from 'node:test'
import assert from 'node:assert/strict'
import { call, ctx, goScreen, newPartner, open, pastDate, postedJournal } from './lib.mjs'

const api = (method, path, body) => call(method, path, body, ctx.preparerToken, ctx.company)
const num = t => BigInt((t.trim() || '0').replace(/\./g, ''))
const day = n => { const d = new Date(); d.setDate(d.getDate() + n); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}` }

async function account(code, name) {
  return (await call('POST', '/accounts', { code, name, parentCode: null, isPostable: true, requiresPartner: false, balanceDisplay: 'Net', openItemNature: 'None', cashKind: 'None', negativeBalancePolicy: 'None' }, await ctx.login('ktt'), ctx.company)).id
}

async function activeContract(partnerId, name) {
  const chief = await ctx.login('ktt'), y = new Date().getFullYear()
  const c = await api('POST', '/contracts', { kind: 'Sales', name, category: 'Quantity', partnerId, effectiveDate: `${y - 1}-01-01`, expirationDate: day(30),
    lines: [{ itemId: ctx.item('DAMSX'), committedQty: '10', unitPrice: '1000', discountRate: '0', taxRate: '8' }] })
  const version = async () => (await api('GET', `/contracts/${c.id}`)).header.version
  await api('POST', `/contracts/${c.id}/submit?version=${await version()}`, {})
  await call('POST', `/contracts/${c.id}/decide?version=${await version()}`, { approve: true, note: null }, chief, ctx.company)
  return { id: c.id, code: (await api('GET', `/contracts/${c.id}`)).header.code }
}

test('R14 P1 lãi lỗ hợp đồng: đổi ngày, tiêu thức thì ẩn số cũ, giữ hợp đồng để nhập trọng số; tính lại khớp máy chủ; chậm, lỗi không đè kết quả mới', { timeout: 180_000 }, async () => {
  const kh = await newPartner('Customer'), stamp = Date.now().toString(36)
  const a = await activeContract(kh.id, `HĐ R14 A ${stamp}`), b = await activeContract(kh.id, `HĐ R14 B ${stamp}`)
  const d = pastDate('02-14'), old = pastDate('01-05'), tag = String(Date.now()).slice(-6)
  // Tài khoản riêng của lần chạy: chi phí chung trong kết quả chỉ gồm 800.000 của bài này.
  const direct = await account(`641${tag}`, 'Chi phí bán hàng R14'), overhead = `627${tag}`, common = await account(overhead, 'Chi phí chung R14')
  await postedJournal('R14 chi phí trực tiếp và chi phí chung', [
    { accountId: direct, side: 'D', amount: '300000', salesContractId: a.id }, { accountId: direct, side: 'D', amount: '100000', salesContractId: b.id },
    { accountId: common, side: 'D', amount: '800000' }, { accountId: ctx.A('RETAINED'), side: 'C', amount: '1200000' }], d)

  const page = await open('ktt')
  await goScreen(page, 'contracts', 'Sales')
  const box = page.locator('section[aria-label="Lãi lỗ theo hợp đồng"]')
  const table = box.getByRole('table', { name: 'Kết quả lãi lỗ theo hợp đồng' })
  const rowOf = c => table.locator('tbody tr', { hasText: c.code })
  const cells = async c => (await rowOf(c).locator('td').allInnerTexts()).map(t => t.trim())
  await box.getByLabel('Từ ngày').fill(d); await box.getByLabel('Đến ngày').fill(d)
  await box.getByLabel('Tài khoản chi phí chung').fill(overhead)
  await box.getByRole('button', { name: 'Xem', exact: true }).click()
  await rowOf(a).waitFor()
  assert.equal((await cells(a))[6], '300.000', 'chi phí trực tiếp của hợp đồng A')
  assert.equal((await cells(b))[6], '100.000')
  // Đối chiếu trong kết quả: chi phí chung đã chia + chưa chia = tổng chi phí chung của máy chủ cùng bộ lọc.
  const server = await api('POST', '/contracts/reports/profit', { from: d, to: d, overheadAccounts: [overhead], basis: 'NetRevenue', manualWeights: null })
  const foot = async k => (await table.locator(`tfoot tr[data-total=${k}] td`).allInnerTexts()).map(t => t.trim())
  assert.equal(num((await foot('contracts'))[5]), BigInt(server.overheadAllocated.split('.')[0]))
  const pending = server.overheadPending === '0' ? 0n : num((await foot('pending'))[2])
  assert.equal(num((await foot('contracts'))[5]) + pending, BigInt(server.overheadTotal.split('.')[0]))
  assert.equal(server.overheadTotal.split('.')[0], '800000', 'chi phí chung không gồm dòng đã gắn hợp đồng')
  assert.equal(num((await foot('contracts'))[4]), server.rows.reduce((s, r) => s + BigInt((r.directCost ?? '0').split('.')[0]), 0n))

  // Đổi từ ngày và tiêu thức: số cũ ẩn, có nhãn cần tính lại, vẫn nhập được trọng số.
  await box.getByLabel('Từ ngày').fill(old)
  await box.getByLabel('Tiêu thức chia chi phí chung').selectOption('Manual')
  await box.locator('[role=status]', { hasText: 'Đã đổi từ ngày, tiêu thức chia' }).waitFor()
  assert.equal((await cells(a))[6], '', 'không hiện số của lần tính cũ')
  assert.equal(await table.locator('tfoot').count(), 0)
  await box.getByLabel('Từ ngày').fill(d)
  await box.getByLabel(`Trọng số ${a.code}`).fill('3'); await box.getByLabel(`Trọng số ${b.code}`).fill('1')
  await box.locator('[role=status]', { hasText: 'Đã đổi tiêu thức chia' }).waitFor()

  // Lần tính thứ nhất về chậm, lần thứ hai về trước: chỉ nhận lần thứ hai.
  let calls = 0
  await page.route('**/api/contracts/reports/profit', async r => { const n = ++calls; const res = await r.fetch(); if (n === 1) await new Promise(x => setTimeout(x, 1500)); await r.fulfill({ response: res }) })
  await box.getByRole('button', { name: 'Tính lại' }).click()
  await box.getByLabel(`Trọng số ${a.code}`).fill('1')   // đổi trọng số trong lúc lần đầu đang chạy
  await box.getByRole('button', { name: 'Tính lại' }).click()
  await box.locator('[role=status]', { hasText: 'Kết quả cho' }).waitFor()
  await page.waitForTimeout(1800)
  const manual = await api('POST', '/contracts/reports/profit', { from: d, to: d, overheadAccounts: [overhead], basis: 'Manual', manualWeights: { [a.id]: '1', [b.id]: '1' } })
  const want = r => r.overhead.split('.')[0].replace(/\B(?=(\d{3})+(?!\d))/g, '.')
  assert.equal((await cells(a))[7], want(manual.rows.find(r => r.contractId === a.id)), 'chi phí chung theo trọng số 1 : 1 của lần bấm sau')
  assert.equal(await box.getByLabel(`Trọng số ${a.code}`).inputValue(), '1')
  assert.match(await box.locator('[role=status]').innerText(), new RegExp(`Kết quả cho ${d.split('-').reverse().join('/')}`))

  // Truy vấn lỗi: báo lỗi, không thay kết quả đang hiện bằng số rỗng hay số 0.
  await page.unroute('**/api/contracts/reports/profit')
  await page.route('**/api/contracts/reports/profit', r => r.abort('internetdisconnected'))
  const before = await cells(a)
  await box.getByRole('button', { name: 'Xem', exact: true }).click()
  await box.locator('.msg.error').first().waitFor()
  assert.deepEqual(await cells(a), before)
})
