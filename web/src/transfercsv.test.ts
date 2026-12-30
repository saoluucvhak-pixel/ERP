import assert from 'node:assert/strict'
import { test } from 'node:test'
import { transferCsv } from './transfercsv.ts'

test('transferCsv: số tài khoản bọc ngoặc kép, không có dấu nháy đơn ở đầu', () => {
  const text = transferCsv([{ number: 'UNC001', beneficiaryName: 'Công ty "Đại Phát"', beneficiaryAccountNo: '0011002200333', beneficiaryBank: 'VCB', amount: '1500000.5', description: 'Trả tiền dăm' }], null)
  const [head, line] = text.split('\r\n')
  assert.equal(head, 'STT;Số UNC;Tên người thụ hưởng;Số tài khoản;Ngân hàng;Số tiền;Loại tiền;Nội dung')
  assert.equal(line, '1;UNC001;"Công ty ""Đại Phát""";"0011002200333";"VCB";1500000,5;VND;"Trả tiền dăm"')
  assert.ok(!line.includes("'0011002200333"))
})

test('transferCsv: ô bắt đầu bằng ký tự công thức vẫn bị vô hiệu hóa', () => {
  const line = transferCsv([{ number: 'UNC002', beneficiaryName: '=A1', beneficiaryAccountNo: '123', beneficiaryBank: 'BIDV', amount: '1', description: '+x' }], 'USD').split('\r\n')[1]
  assert.equal(line, `1;UNC002;"'=A1";"123";"BIDV";1;USD;"'+x"`)
})
