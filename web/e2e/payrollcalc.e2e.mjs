// Đợt 27/12/2026: lập bảng lương trên phần mềm, giảm trừ TNCN từ thiện và hưu trí, bàn giao công trình thành thẻ tài sản.
import test from 'node:test'
import assert from 'node:assert/strict'
import { call, ctx, goScreen, isoToday, labelled, yearDay, newPartner, open, pick, postedJournal, visible } from './lib.mjs'

const tag = Date.now().toString(36).slice(-5).toUpperCase(), day = isoToday()
const shot = async (page, name) => { if (process.env.E2E_OUT) await page.screenshot({ path: `${process.env.E2E_OUT}/${name}.png`, fullPage: true }) }
const box = page => page.locator('.modal'), field = (scope, label) => labelled(scope, label).locator('input')
const cells = row => row.locator('td').allTextContents()
async function account(code, name) {
  const found = (await call('GET', '/accounts', null, ctx.preparerToken, ctx.company)).find(a => a.code === code)
  return found?.id ?? (await call('POST', '/accounts', { code, name, parentCode: null, isPostable: true, requiresPartner: false, balanceDisplay: 'Net', openItemNature: 'None', cashKind: 'None', negativeBalancePolicy: 'None' }, await ctx.login('ktt'), ctx.company)).id
}

test('lương: khai tham số, hồ sơ, tính, sửa tay, xác nhận thành chứng từ nháp', { timeout: 180_000 }, async () => {
  const nv = await newPartner('Employee'), chief = await ctx.login('ktt')
  await call('POST', '/tax/pit/profiles', { employeeId: nv.id, effectiveFrom: yearDay('01-01'), effectiveTo: null, resident: true, hasContract: true, authorizesSettlement: true, taxCode: null }, chief, ctx.company)
  const page = await open('ktt'); await goScreen(page, 'payrollcalc', undefined, { tab: 'policy' })
  await visible(page, 'text=Chưa có tham số nào'); await page.getByRole('button', { name: 'Khai tham số mới' }).click()
  const save = box(page).getByRole('button', { name: 'Lưu' }); assert.ok(await save.isDisabled())
  assert.equal(await field(box(page), 'Mức trần lương đóng BHTN').inputValue(), '', 'phần mềm không tự đặt mức trần')
  await labelled(box(page), 'Hiệu lực từ').locator('input').fill(yearDay('01-01'))
  for (const [label, value] of [['Người lao động đóng BHXH', '8'], ['Người lao động đóng BHYT', '1,5'], ['Người lao động đóng BHTN', '1'], ['Doanh nghiệp đóng BHXH', '17,5'], ['Doanh nghiệp đóng BHYT', '3'], ['Doanh nghiệp đóng BHTN', '1'], ['Kinh phí công đoàn', '2'],
    ['Mức trần lương đóng BHXH', '20000000'], ['Mức trần lương đóng BHTN', '30000000'], ['Thuế suất người cư trú', '10'], ['Khấu trừ khi mỗi lần', '5000000'], ['Thuế suất người không', '20'], ['Số giờ làm việc', '8'], ['Làm thêm ngày thường', '150'], ['Làm thêm ngày nghỉ', '200'], ['Làm thêm ngày lễ', '300'], ['Trả thêm cho giờ', '30'],
    ['tối đa một tháng', '40'], ['tối đa một năm', '200'], ['Căn cứ pháp lý', 'Văn bản thử'], ['Căn cứ miễn thuế làm thêm', 'Điều 26 (thử)']]) await field(box(page), label).fill(value)
  assert.ok(await save.isDisabled(), 'chưa chọn cách miễn thuế làm thêm giờ')
  await labelled(box(page), 'Tiền làm thêm giờ được').locator('select').selectOption('Whole'); await shot(page, 'policy'); await save.click()
  await visible(page, 'text=BHXH 8%, BHYT 1,5%, BHTN 1%'); await shot(page, 'policies')

  await page.getByRole('button', { name: 'Hồ sơ lương' }).click(); await page.getByRole('button', { name: 'Khai mức lương' }).click()
  await pick(labelled(box(page), 'Nhân viên'), nv.id, nv.code); await field(box(page), 'Lương thỏa thuận').fill('41600000'); await field(box(page), 'Lương đóng bảo hiểm').fill('41600000')
  await labelled(box(page), 'Hiệu lực từ').locator('input').fill(yearDay('01-01')); await shot(page, 'pay-modal'); await save.click(); await visible(page, 'text=Đã khai mức lương cho 1 người.'); await visible(page, `text=${nv.code}`); await shot(page, 'pay')

  await page.getByRole('button', { name: 'Bảng lương tháng', exact: true }).click(); await page.getByRole('button', { name: 'Lập bảng lương tháng' }).click()
  await page.getByRole('button', { name: /^Thêm tất cả người có hồ sơ lương \([1-9]/ }).click()
  await field(page, 'Ngày hạch toán').fill(day); await field(page, 'Ngày công chuẩn').fill('26'); await page.getByRole('button', { name: 'Điền đủ công cho ô trống' }).click()
  assert.equal(await page.getByLabel(`Ngày công ${nv.code}`).inputValue(), '26')
  await page.getByLabel(`Làm thêm ngày thường ${nv.code}`).fill('10'); await page.getByLabel(`Thưởng, phụ cấp khác ${nv.code}`).fill('1000000')
  await page.getByRole('button', { name: 'Tính và lưu nháp' }).click()
  // Lương giờ 41.600.000 / 26 / 8 = 200.000; làm thêm 10 giờ × 150% = 3.000.000, miễn thuế toàn bộ. Bảo hiểm: 20 triệu × 9,5% + 30 triệu × 1% = 2.200.000.
  const line = page.locator('tbody tr', { hasText: nv.code }); await line.filter({ hasText: '45.600.000' }).waitFor(); await shot(page, 'run')
  const seen = await cells(line); assert.deepEqual(seen.slice(8, 11), ['45.600.000', '3.000.000', '2.200.000'])
  const tax = Number(seen[11].replaceAll('.', '')); assert.ok(tax > 0); assert.equal(Number(seen[12].replaceAll('.', '')), 45_600_000 - 2_200_000 - tax)
  await line.getByRole('button', { name: 'Chi tiết' }).click(); await visible(box(page), 'text=lũy tiến từng phần'); await shot(page, 'detail')
  await field(box(page), 'Thuế TNCN sửa tay').fill('123000'); assert.ok(await box(page).getByRole('button', { name: 'Nhận' }).isDisabled(), 'sửa tay phải có lý do')
  await field(box(page), 'Lý do sửa tay').fill('Theo quyết toán'); await box(page).getByRole('button', { name: 'Nhận' }).click()
  assert.ok(await page.getByRole('button', { name: 'Xác nhận, lập chứng từ nháp' }).isDisabled(), 'đang sửa thì chưa xác nhận được')
  await page.getByRole('button', { name: 'Tính và lưu nháp' }).click(); await line.filter({ hasText: '123.000' }).waitFor()
  await page.getByRole('button', { name: 'Xác nhận, lập chứng từ nháp' }).click(); await visible(page, 'text=/Đã xác nhận bảng lương .* và lập chứng từ nháp/'); await visible(page, 'text=Đã xác nhận'); await shot(page, 'runs')
  const items = (await call('GET', '/tax/pit/records', null, chief, ctx.company)).items.filter(i => i.employeeId === nv.id); assert.deepEqual(items.map(i => [i.kind, i.amount]), [['ExemptInSheet', '3000000']])

  await goScreen(page, 'tax', undefined, { tab: 'pit' }); await page.getByRole('button', { name: 'Hồ sơ người lao động' }).click(); await page.getByRole('button', { name: 'Thêm từ thiện, hưu trí tự nguyện' }).click()
  await pick(labelled(box(page), 'Người lao động'), nv.id, nv.code); await field(box(page), 'Số tiền').fill('500000'); await field(box(page), 'Nội dung').fill('Ủng hộ quỹ')
  assert.equal(await labelled(box(page), 'Thuế đã khấu trừ').count(), 0); assert.ok(await save.isDisabled(), 'phải có chứng từ chứng minh')
  await field(box(page), 'Căn cứ, số chứng từ').fill(`BN-${tag}`); await shot(page, 'relief'); await save.click(); await page.locator('tr', { hasText: `BN-${tag}` }).filter({ hasText: 'từ thiện' }).waitFor()
})

test('công trình: bàn giao một phần thành tài sản, ghi sổ, tạo thẻ, S52 trừ đúng số', { timeout: 150_000 }, async () => {
  const cip = await account('2412', 'Xây dựng cơ bản (thử)'), cost = await account('2111', 'Nhà cửa (thử)'), wear = await account('2141', 'Hao mòn (thử)'), chief = await ctx.login('ktt')
  const v = await postedJournal(`Xây xưởng ${tag}`, [{ accountId: cip, side: 'D', amount: '9000000' }, { accountId: ctx.A('BANK'), side: 'C', amount: '9000000' }])
  const { id } = await call('POST', '/books/construction/projects', { code: `BG${tag}`, name: 'Xưởng bàn giao', workItem: 'Xưởng 1', startedOn: null, completedOn: null, budget: null, rowVersion: 0 }, chief, ctx.company)
  const line = (await call('GET', `/books/construction/lines?from=${day}&to=${day}&onlyOpen=true`, null, chief, ctx.company)).find(l => l.voucherId === v.id)
  await call('PUT', `/books/construction/lines/${line.journalLineId}`, { parts: [{ projectId: id, kind: 'Building', amount: '7000000' }, { projectId: id, kind: 'Other', amount: '2000000' }] }, chief, ctx.company)

  const page = await open('ktt'); await goScreen(page, 'detailforms', undefined, { tab: 'S52-DN' })
  const panel = page.getByLabel('Bàn giao công trình', { exact: true }), row = panel.locator('tr', { hasText: `BG${tag}` }).first(); await row.waitFor()
  assert.deepEqual((await cells(row)).slice(1, 7), ['7.000.000', '0', '0', '0', '2.000.000', '9.000.000'])
  await row.getByRole('button', { name: 'Lập biên bản bàn giao' }).click(); const make = box(page).getByRole('button', { name: 'Lập biên bản, chứng từ nháp' })
  await box(page).getByRole('button', { name: 'Lấy toàn bộ còn lại' }).click(); assert.equal(await box(page).getByLabel('Xây lắp 1').inputValue(), '7.000.000')
  await box(page).getByLabel('Xây lắp 1').fill('6000000'); await pick(box(page).getByLabel('Tài khoản nguyên giá 1'), cost, '2111'); assert.ok(await make.isDisabled(), 'phải xem trước')
  await box(page).getByRole('button', { name: 'Xem trước bút toán' }).click(); await visible(box(page), 'td:has-text("8.000.000")'); await shot(page, 'handover'); await make.click()
  await visible(page, 'text=/Đã lập biên bản/'); const [h] = await call('GET', `/books/construction/handovers?projectId=${id}`, null, chief, ctx.company)
  let doc = await call('GET', `/vouchers/${h.voucherId}`, null, chief, ctx.company)
  assert.deepEqual([doc.status, doc.totalDebit], ['Draft', '8000000'])
  doc = await call('POST', `/vouchers/${h.voucherId}/submit?rowVersion=${doc.rowVersion}`, {}, chief, ctx.company)
  await call('PUT', '/settings/approval', { requireDistinctApprover: false }, chief, ctx.company)
  try { for (const step of ['approve', 'post']) doc = await call('POST', `/vouchers/${h.voucherId}/${step}?rowVersion=${doc.rowVersion}`, {}, chief, ctx.company) } finally { await call('PUT', '/settings/approval', { requireDistinctApprover: true }, chief, ctx.company) }

  await goScreen(page, 'home'); await goScreen(page, 'detailforms', undefined, { tab: 'S52-DN' }); await row.filter({ hasText: '1.000.000' }).waitFor()
  assert.deepEqual((await cells(row)).slice(1, 7), ['1.000.000', '0', '0', '0', '0', '1.000.000'])
  await panel.locator('tr', { hasText: h.number }).getByRole('button', { name: 'Tạo thẻ tài sản' }).click()
  await field(box(page), 'Mã thẻ').fill(`TS${tag}`); await pick(box(page).getByLabel('Tài khoản hao mòn'), wear, '2141'); await pick(box(page).getByLabel('Tài khoản chi phí'), ctx.A('EXP'), 'EXP'); await field(box(page), 'Thời gian sử dụng').fill('120'); await shot(page, 'card')
  await box(page).getByRole('button', { name: 'Lập thẻ' }).click(); await visible(page, `text=/Đã lập thẻ nháp TS${tag}/`); await panel.locator('tr', { hasText: h.number }).filter({ hasText: `thẻ TS${tag} nháp` }).waitFor(); await shot(page, 'handover-list')
  await page.getByRole('button', { name: `Mở thẻ TS${tag}` }).click(); await page.locator('tr', { hasText: `TS${tag}` }).filter({ hasText: '8.000.000' }).waitFor()
})
