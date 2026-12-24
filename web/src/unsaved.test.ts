import { test } from 'node:test'
import assert from 'node:assert/strict'
import { registerAskHost, type AskRequest } from './ask.ts'
import { confirmDiscard, confirmLeave, hasUnsavedWork } from './unsaved.ts'

test('không có gì dở dang thì đi tiếp, không hỏi', async () => {
  const asked: AskRequest[] = []
  registerAskHost(r => { asked.push(r); r.resolve(null) })
  assert.equal(hasUnsavedWork(), false)
  assert.equal(await confirmLeave(), true); assert.equal(await confirmDiscard(false), true)
  assert.equal(asked.length, 0)
  registerAskHost(null)
})

test('đang nhập dở: hỏi bằng hộp của ứng dụng, chỉ bấm đồng ý mới bỏ nội dung', async () => {
  let answer: Record<string, string> | null = null, title = ''
  registerAskHost(r => { title = r.options.title; r.resolve(answer) })
  assert.equal(await confirmDiscard(true), false, 'Esc, ✕ hoặc nút thôi: giữ nội dung')
  assert.match(title, /Bỏ nội dung/)
  answer = {}
  assert.equal(await confirmDiscard(true), true)
  registerAskHost(null)
})
