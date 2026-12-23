import test from 'node:test'
import assert from 'node:assert/strict'
import { askErrors, askForm, askReversal, askText, registerAskHost, type AskRequest } from './ask.ts'

test('hộp hỏi: báo lỗi từng ô, bắt buộc lý do, ngày đảo không trước ngày ghi sổ', async () => {
  let req: AskRequest | undefined
  registerAskHost(r => { req = r })
  const p = askReversal('PC001', '2026-03-10')
  const f = req!.options.fields!
  assert.deepEqual(Object.keys(askErrors(f, { reason: '  ', date: '2026-03-10' })), ['reason'])
  assert.deepEqual(Object.keys(askErrors(f, { reason: 'x', date: '2026-03-09' })), ['date'])
  assert.deepEqual(Object.keys(askErrors(f, { reason: 'x', date: '' })), ['date'])
  assert.deepEqual(askErrors(f, { reason: 'x', date: '2026-03-10' }), {})
  req!.resolve({ reason: 'x', date: '2026-03-10' })
  assert.deepEqual(await p, { reason: 'x', date: '2026-03-10' })
  const t = askText('Lý do hủy:')
  assert.equal(req!.options.title, 'Lý do hủy')
  req!.resolve(null)
  assert.equal(await t, null)
  registerAskHost(null)
  assert.equal(await askForm({ title: 'sau khi đăng xuất' }), null)
})
