import assert from 'node:assert/strict'
import test from 'node:test'
import { sourceAccounts } from './drill.ts'

const map = new Map(['111', '131', '511', '214'].map(code => [code, { code }]))
const codes = (s: string) => sourceAccounts(s, map).map(a => a.code)

test('nguồn của chỉ tiêu: tài khoản đơn, cặp đối ứng, nhãn cột và loại chứng từ đều mở được Sổ chi tiết', () => {
  assert.deepEqual(codes('111'), ['111'])
  assert.deepEqual(codes('511 / 131'), ['511', '131'])
  assert.deepEqual(codes('[Cuối năm] 214'), ['214'])
  assert.deepEqual(codes('111 (CP, CR)'), ['111'])
})
test('nguồn của chỉ tiêu: không đoán tài khoản từ nguồn khác', () => {
  for (const s of ['hằng số', 'LCTT 01', '1111']) assert.deepEqual(codes(s), [])
})
