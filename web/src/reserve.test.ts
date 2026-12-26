import test from 'node:test'
import assert from 'node:assert/strict'
import { reserveText } from './reserve.ts'

const line = (itemCode: string, newlyReserved: string, waiting: string) => ({ itemCode, newlyReserved, waiting })

test('kết quả giữ thêm hàng nói rõ phần vừa giữ và phần còn chờ', () => {
  assert.equal(reserveText('SO1', [line('DAM', '6', '4')]), 'SO1: giữ thêm DAM 6; còn chờ hàng DAM 4.')
  assert.equal(reserveText('SO1', [line('DAM', '1250.5', '0'), line('GO', '0', '0')]), 'SO1: giữ thêm DAM 1.250,5. Đơn đã giữ đủ hàng.')
  assert.equal(reserveText('SO1', [line('DAM', '0', '4')]), 'SO1: chưa giữ thêm được, kho chưa có hàng khả dụng; còn chờ hàng DAM 4.')
  assert.equal(reserveText('SO1', [line('DAM', '0', '0')]), 'SO1: đơn đã giữ đủ hàng, không cần giữ thêm.')
})
