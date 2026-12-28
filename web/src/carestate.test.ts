import test from 'node:test'
import assert from 'node:assert/strict'
import { CARE_CHIPS, careMatches, careNote, mergeSources, type CareRow } from './carestate.ts'
import { sharesBody } from './overhead.ts'
import { addMoney, parseMoney } from './money.ts'
import { allocationBody } from './allocation.ts'

const row = (p: Partial<CareRow> = {}): CareRow => ({ assetId: 'a', department: null, custodian: null, repairCount: 0, repairCost: '0', provisional: '0', declared: '0', overhaulCost: '0', overhaulAllocated: '0', totalCare: '0', cost: '100', carePercent: '0',
  insurance: 'Valid', insuredUntil: null, warranty: 'None', warrantyUntil: null, inspection: 'Valid', inspectedUntil: null, underRepair: false, suspended: false, depreciationPaused: false, ...p })
const hit = (c: CareRow | undefined, status = 'Active') => CARE_CHIPS.filter(x => careMatches(x.key, status, c)).map(x => x.key)

test('nhóm lọc nhanh theo tình trạng tài sản', () => {
  assert.deepEqual(hit(row()), [])
  assert.deepEqual(hit(row({ insurance: 'None' })), ['noInsurance'])
  assert.deepEqual(hit(row({ insurance: 'Expiring' })), ['expiring']); assert.deepEqual(hit(row({ inspection: 'Expired' })), ['expiring'])
  assert.deepEqual(hit(row({ warranty: 'Expired' })), [], 'hết bảo hành không phải việc phải nhắc')
  assert.deepEqual(hit(row({ underRepair: true, suspended: true })), ['underRepair', 'suspended'])
  assert.deepEqual(hit(row({ carePercent: '29.99' })), []); assert.deepEqual(hit(row({ carePercent: '30' })), ['highCare'])
})

test('thẻ đã ghi giảm, thẻ nháp hoặc chưa có tình trạng thì không vào nhóm nào', () => {
  for (const s of ['Draft', 'Disposed', 'Cancelled']) assert.deepEqual(hit(row({ insurance: 'None', underRepair: true }), s), [])
  assert.deepEqual(hit(undefined), [])
})

test('ghi rõ phần chi phí sửa chữa chưa khớp chứng từ', () => {
  const money = (v: string) => v
  assert.equal(careNote(row(), money), '')
  assert.equal(careNote(row({ provisional: '5' }), money), 'Gồm tạm tính 5 chờ tính giá xuất kho.')
  assert.equal(careNote(row({ provisional: '5', declared: '7' }), money), 'Gồm tạm tính 5 chờ tính giá xuất kho; khai tay 7 chưa gắn chứng từ.')
})

test('dòng chứng từ gắn thêm: giữ phần cũ, cộng dồn cùng dòng, số sai thì báo lỗi', () => {
  const add = (a: string, b: string) => addMoney([a, b])
  assert.deepEqual(mergeSources([{ journalLineId: 'x', amount: '100' }], [['y', '50'], ['x', '20']], add), [{ journalLineId: 'x', amount: '120' }, { journalLineId: 'y', amount: '50' }])
  assert.throws(() => mergeSources([], [['y', null]], add), /không hợp lệ/)
})

test('hệ số phân bổ chỉ gửi với tiêu thức nhập tay và không được trống', () => {
  assert.deepEqual(sharesBody('OutputQuantity', ['a'], { a: '3' }, parseMoney), [{ costObjectId: 'a', weight: null }])
  assert.deepEqual(sharesBody('Manual', ['a', 'b'], { a: '1.500', b: '2,5' }, parseMoney), [{ costObjectId: 'a', weight: '1500' }, { costObjectId: 'b', weight: '2.5' }])
  assert.throws(() => sharesBody('Manual', ['a', 'b'], { a: '1' }, parseMoney), /hệ số/)
})

test('thẻ chi phí trả trước mang theo tài sản gốc và phiếu sửa chữa; thẻ CCDC thì không', () => {
  const d = { kind: 'Prepaid' as const, quantity: '', quantityUnit: '', contractRef: '', supplierId: '', parentAssetId: 'p', sourceRepairId: 'r' }
  assert.deepEqual(allocationBody(d), { kind: 'Prepaid', contractRef: null, supplierId: null, parentAssetId: 'p', sourceRepairId: 'r' })
  assert.ok(!('parentAssetId' in allocationBody({ ...d, kind: 'Tool' })))
})
