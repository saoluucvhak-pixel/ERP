import test from 'node:test'
import assert from 'node:assert/strict'
import { emptyAsset, handoverBody, leftAfter } from './handover.ts'
import { draftOf, lineBody, mergeTimesheet, newLine, policyBody, policyDraft, POLICY_FIELDS, targetOf, EXPENSE_GROUPS, type Policy, type RunLine } from './payrollrun.ts'

const an = { employeeId: 'a', code: 'NV1', name: 'An' }, binh = { employeeId: 'b', code: 'NV2', name: 'Bình' }

test('dòng bảng lương: ô trống là 0, ô sửa tay trống là không sửa, công phải nhập', () => {
  const { body } = lineBody({ ...newLine(an, '25,5'), bonus: '1.500.000', deduction: '200000' })
  assert.deepEqual([body!.actualDays, body!.bonus, body!.deduction, body!.nightHours, body!.taxOverride, body!.insuranceBaseOverride, body!.expenseGroup], ['25.5', '1500000', '200000', '0', null, null, null])
  assert.equal(lineBody({ ...newLine(an, '26'), taxOverride: '0' }).body!.taxOverride, '0', 'sửa thuế về 0 khác với không sửa')
  assert.match(lineBody(newLine(an)).error!, /NV1: Ngày công chưa nhập/)
  assert.match(lineBody({ ...newLine(an, '26'), nightHours: '1.500?' }).error!, /Giờ đêm không phải số hợp lệ/)
})

test('mở bảng lương đã lưu rồi gửi lại giữ nguyên số', () => {
  const saved = { employeeId: 'a', actualDays: '25.5', overtimeWeekdayHours: '1.25', overtimeWeekendHours: '0', overtimeHolidayHours: '0', nightHours: '0', bonus: '1500000', exemptOther: '0', deduction: '0', insuranceBaseOverride: null, taxOverride: '0', exemptOtherBasis: null, settleJournalLineId: null,
    adjustReason: 'Theo biên bản', expenseGroup: 'DirectLabor', costObjectId: 'o1', constructionProjectId: null } as unknown as RunLine
  const { body } = lineBody(draftOf('NV1', 'An', saved))
  for (const [k, v] of Object.entries(body!)) assert.equal(v, saved[k as keyof RunLine], k)
})

test('dán bảng công: khớp theo nhân viên, thêm người mới, ô trống không xóa số đã nhập', () => {
  const before = [{ ...newLine(an, '26'), bonus: '100.000' }], cell = (value: string) => ({ value })
  const after = mergeTimesheet(before, [{ cells: { employee: cell('a'), actualDays: cell('24'), bonus: cell('') } }, { cells: { employee: cell('b'), actualDays: cell('20'), nightHours: cell('8') } }], [an, binh])
  assert.deepEqual(after.map(l => [l.code, l.actualDays, l.bonus, l.nightHours]), [['NV1', '24', '100.000', ''], ['NV2', '20', '', '8']])
  assert.equal(before[0].actualDays, '26', 'bản cũ còn nguyên để hoàn tác')
})

test('tham số: lần đầu để trống, lần sau điền sẵn số đã khai; phải chọn cách miễn thuế và ghi căn cứ', () => {
  const first = policyDraft(undefined)
  assert.ok(POLICY_FIELDS.every(([k]) => first[k] === '') && first.overtimeExemption === '')
  const last = { ...Object.fromEntries(POLICY_FIELDS.map(([k]) => [k, '1.5'])), overtimeExemption: 'Whole', overtimeBasis: 'Luật' } as unknown as Policy
  const d = { ...policyDraft(last), effectiveFrom: '2026-07-01', legalBasis: 'Nghị định' }
  assert.equal(policyBody(d).body!.employeeSocialPercent, '1.5')
  assert.match(policyBody({ ...d, overtimeExemption: '' }).error!, /miễn thuế/)
  assert.match(policyBody({ ...d, legalBasis: ' ' }).error!, /căn cứ/)
  assert.match(policyBody({ ...d, socialHealthCap: '' }).error!, /Mức trần/)
})

test('bàn giao công trình: phần còn lại trừ các tài sản đang nhập; ô trống không thành phần 0', () => {
  const remaining = { building: '700', toInstall: '0', ready: '300', tools: '0', other: '50', total: '1050' }, a = { ...emptyAsset('Nhà xưởng'), assetAccountId: 'x' }, b = { ...emptyAsset('Máy'), assetAccountId: 'y' }
  a.parts = { ...a.parts, Building: '600', Other: '50' }; b.parts = { ...b.parts, EquipmentReady: '300', Building: '200' }
  assert.deepEqual(leftAfter(remaining, [a, b]), { Building: '-100', EquipmentToInstall: '0', EquipmentReady: '0', Tools: '0', Other: '0' })
  const head = { date: '2026-06-30', workItem: 'Xưởng 1', note: '' }
  assert.deepEqual(handoverBody(head, [a]).body, { date: '2026-06-30', workItem: 'Xưởng 1', note: null, assets: [{ name: 'Nhà xưởng', assetAccountId: 'x', parts: [{ kind: 'Building', amount: '600' }, { kind: 'Other', amount: '50' }] }] })
  assert.match(handoverBody(head, [emptyAsset('Kho')]).error!, /chọn tài khoản nguyên giá/)
  assert.match(handoverBody(head, [{ ...emptyAsset('Kho'), assetAccountId: 'x' }]).error!, /nhập giá trị/)
})

test('nhóm chi phí: sản xuất gắn đối tượng giá thành, công trình gắn công trình, còn lại không gắn', () => {
  assert.deepEqual(Object.keys(EXPENSE_GROUPS).map(g => [g, targetOf(g)]), [['General', null], ['DirectLabor', 'object'], ['FactoryOverhead', 'object'], ['Production', 'object'], ['Selling', null], ['Admin', null], ['Construction', 'project']])
})
