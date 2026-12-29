import { test } from 'node:test'
import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'

// Đọc thẳng mã nguồn các màn (không cần dựng React): giữ các chỗ đã sửa trong đợt rà mã 29/12/2026 khỏi quay lại cách cũ.
const source = (f: string) => readFileSync(new URL(f, import.meta.url), 'utf8')

test('lệnh bán hàng, phiếu giao hàng: số lượng gõ sai hay còn hai cách hiểu thì báo lỗi, không lọc bỏ dòng', () => {
  const code = source('Revenue.tsx')
  assert.equal((code.match(/optionalQuantity\(/g) ?? []).length, 2)
  assert.doesNotMatch(code, /parseMoney\((qty|delivering\.qty)\[/)
})

test('lập đơn mua từ đề nghị: thuế suất đọc bằng optionalRate ("10%" báo lỗi, không thành không thuế)', () => {
  const code = source('PurchaseRequests.tsx')
  assert.match(code, /vatRate: optionalRate\(v\.vat,/)
  assert.doesNotMatch(code, /vatRate: v\.vat\.trim\(\) \? parseMoney/)
})

test('đề nghị mua hàng: biểu mẫu và phần lập đơn mua hỏi trước khi bỏ nội dung đang nhập', () => {
  const code = source('PurchaseRequests.tsx')
  assert.match(code, /useOpenGuard\(form,/)
  assert.match(code, /useOpenGuard\(order,/)
  // Mọi chỗ thay hay đóng biểu mẫu đi qua openForm (có hỏi); ngoài sửa chính biểu mẫu đang mở ({ ...form }), chỉ lưu xong mới đóng thẳng.
  const calls = code.match(/setForm\([^{ );]*\)?/g) ?? []
  assert.deepEqual(calls.filter(x => x !== 'setForm(' && x !== 'setForm(next)'), ['setForm(null)'])
  assert.match(code, /setForm\(null\); setOpen\(r\.id\); setInfo\(`Đã lưu đề nghị/)
})

test('quyết toán tạm ứng: thuế suất, tiền thuế của dòng có hóa đơn gõ sai thì báo lỗi, không lưu trống hay 0', () => {
  const code = source('Advances.tsx')
  assert.match(code, /vatRate: optionalRate\(l\.vatRate,/)
  assert.match(code, /vatAmount: optionalAmount\(l\.vatAmount,/)
  assert.doesNotMatch(code, /vatAmount: parseMoney\(l\.vatAmount\) \?\? '0'/)
})
