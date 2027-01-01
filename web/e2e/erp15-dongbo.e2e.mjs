// ERP 15 (rà soát 01/01/2027), phát hiện 2 và 3: đổi ngày nhanh thì phản hồi của ngày cũ về muộn (kể cả lỗi) không được ghi đè số của ngày mới;
// tên tệp, tiêu đề và dòng dữ liệu xuất Excel lấy từ cùng một lần tải; đang tải thì không cho xuất.
import test from 'node:test'
import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { readXlsx } from '../src/sheetread.ts'
import { goScreen, isoToday, open, saveDownload } from './lib.mjs'

const year = Number(isoToday().slice(0, 4)) + 1, A = `${year}-04-02`, B = `${year}-04-03`, C = `${year}-04-04`, D = `${year}-04-05`
const vn = d => `${d.slice(8)}/${d.slice(5, 7)}/${d.slice(0, 4)}`
const json = (route, body, status = 200) => route.fulfill({ status, contentType: 'application/json', body: JSON.stringify(body) })
// Ngày chậm trả lời sau 700 ms, ngày nhanh trả lời sau 10 ms; ngày lỗi trả 500 sau 700 ms.
const slowFast = (page, pattern, answer) => page.route(pattern, async route => {
  const asOf = new URL(route.request().url()).searchParams.get('asOf') ?? isoToday()
  const late = asOf === A || asOf === C
  await new Promise(r => setTimeout(r, late ? 700 : 10))
  if (asOf === C) return json(route, { code: 'TEST', message: 'Lỗi của ngày cũ' }, 500)
  return json(route, answer(asOf))
})
const answered = (page, pattern, day) => page.waitForResponse(r => pattern.test(r.url()) && r.url().includes(`asOf=${day}`)).then(r => r.finished())
// Phản hồi đã về trình duyệt; chờ thêm một nhịp để màn (nếu còn lỗi) kịp ghi đè, rồi mới kiểm là không bị ghi đè.
const settle = page => page.waitForTimeout(400)
const flat = rows => rows.flat().map(String)

async function checkExport(page, name, day, want, not) {
  const exportBtn = page.getByRole('button', { name: 'Xuất Excel' }).first()
  await exportBtn.waitFor(); assert.ok(await exportBtn.isEnabled(), 'số của ngày mới đã về thì được xuất')
  const file = await saveDownload(page, exportBtn, name)
  assert.match(file.suggestedFilename(), new RegExp(day), 'tên tệp theo ngày của số liệu')
  const cells = flat(await readXlsx(new Uint8Array(readFileSync(await file.path()))))
  assert.ok(cells.some(c => c.includes(`Tính đến ngày ${vn(day)}`)), 'tiêu đề theo ngày của số liệu')
  assert.ok(cells.includes(want), `tệp phải có số ${want} của ngày ${day}`)
  assert.ok(!cells.includes(not), `tệp không được có số ${not} của ngày cũ`)
}

test('ERP 15-2: vốn góp, đổi ngày 02/04 → 03/04 nhanh thì phản hồi 02/04 về muộn không ghi đè; lỗi về muộn cũng bỏ', { timeout: 60_000 }, async () => {
  const page = await open('ktt')
  const pattern = /\/api\/equity\/shareholders\?asOf=/
  const contributed = { [A]: '200', [B]: '300', [D]: '400' }
  await slowFast(page, pattern, asOf => [{ id: 'h1', partnerId: 'p1', partnerCode: 'CSH-E15', partnerName: 'Chủ sở hữu thử', isIndividual: true, isActive: true, committedCapital: '1000', contributed: contributed[asOf] ?? '100', remaining: '0', ownershipPercent: '55' }])
  await goScreen(page, 'equity')
  const day = page.locator('label:has-text("Tính đến ngày") input').first(), cell = v => page.locator('td', { hasText: new RegExp(`^${v}$`) }).first()
  await cell('100').waitFor()
  const lateA = answered(page, pattern, A)
  await day.fill(A)
  assert.ok(await page.getByRole('button', { name: 'Xuất Excel' }).first().isDisabled(), 'đang tải ngày mới thì không cho xuất')
  await day.fill(B)
  await cell('300').waitFor()
  await lateA; await settle(page)
  assert.equal(await cell('200').count(), 0, 'số 200 của ngày 02/04 không được ghi đè số 300 của ngày 03/04')
  await cell('300').waitFor()
  await checkExport(page, 'erp15-von-gop', B, '300', '200')

  const lateC = answered(page, pattern, C)
  await day.fill(C); await day.fill(D)
  await cell('400').waitFor()
  await lateC; await settle(page)
  assert.equal(await page.locator('text=Lỗi của ngày cũ').count(), 0, 'lỗi của ngày cũ về muộn không được hiện')
  await checkExport(page, 'erp15-von-gop-2', D, '400', '300')
})

test('ERP 15-3: nợ khó đòi, đổi ngày nhanh thì dòng, tiêu đề và tên tệp xuất cùng một ngày', { timeout: 60_000 }, async () => {
  const page = await open('ktt')
  const pattern = /\/api\/sales-approvals\/bad-debts\?asOf=/
  const partner = { [A]: 'KH-0204', [B]: 'KH-0304', [D]: 'KH-0504' }
  await slowFast(page, pattern, asOf => [{ writeOffId: 'w1', number: 'XN-E15', partnerId: 'p1', partnerCode: partner[asOf] ?? 'KH-HOMNAY', partnerName: 'Khách thử', writtenOffOn: `${year}-01-10`, voucherNumber: 'PK-E15', reason: 'Phá sản', basis: 'Quyết định thử', documents: 'HĐ thử', currency: null, foreignAmount: null, amount: '5000', provision: '0', expense: '5000', trackingYears: 5, trackUntil: null, recovered: '0', recoveredForeign: null, remaining: '5000', trackingEnded: false, recoveries: [] }])
  await goScreen(page, 'salesapproval')
  await page.getByRole('button', { name: 'Nợ khó đòi đã xử lý' }).click()
  const day = page.locator('label:has-text("Tính đến ngày") input').first(), who = code => page.locator('td', { hasText: code }).first()
  await who('KH-HOMNAY').waitFor()
  const lateA = answered(page, pattern, A)
  await day.fill(A)
  assert.ok(await page.getByRole('button', { name: 'Xuất Excel' }).first().isDisabled(), 'đang tải ngày mới thì không cho xuất')
  await day.fill(B)
  await who('KH-0304').waitFor()
  await lateA; await settle(page)
  assert.equal(await who('KH-0204').count(), 0, 'dòng của ngày 02/04 không được thay dòng của ngày 03/04')
  await checkExport(page, 'erp15-no-kho-doi', B, 'KH-0304 – Khách thử', 'KH-0204 – Khách thử')

  const lateC = answered(page, pattern, C)
  await day.fill(C); await day.fill(D)
  await who('KH-0504').waitFor()
  await lateC; await settle(page)
  assert.equal(await page.locator('text=Lỗi của ngày cũ').count(), 0, 'lỗi của ngày cũ về muộn không được hiện')
  assert.ok(await page.getByRole('button', { name: 'Xuất Excel' }).first().isEnabled())
})

test('ERP 15: tuổi nợ tạm ứng, phản hồi của ngày cũ về muộn không ghi đè ngày mới', { timeout: 60_000 }, async () => {
  const page = await open('ktt')
  const pattern = /\/api\/advances\/aging\?asOf=/
  const code = { [A]: 'NV-0204', [B]: 'NV-0304' }
  await slowFast(page, pattern, asOf => [{ employeeId: 'e1', employeeCode: code[asOf] ?? 'NV-HOMNAY', employeeName: 'Nhân viên thử', notDue: '100', over1To30: '0', over31To60: '0', over60: '0', owed: '0', total: '100' }])
  await goScreen(page, 'advances')
  await page.getByRole('button', { name: 'Tuổi nợ tạm ứng' }).click()
  const who = c => page.locator('td', { hasText: c }).first()
  await who('NV-HOMNAY').waitFor()
  const day = page.getByLabel('Xem sổ tại ngày'), lateA = answered(page, pattern, A)
  await day.fill(A); await day.fill(B)
  await who('NV-0304').waitFor()
  await lateA; await settle(page)
  assert.equal(await who('NV-0204').count(), 0, 'tuổi nợ của ngày 02/04 không được thay ngày 03/04')
})
