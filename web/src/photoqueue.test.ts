import test from 'node:test'
import assert from 'node:assert/strict'
import { notSent, PhotoRefused, sendPhotos, type PhotoItem } from './photoqueue.ts'

test('LT24: ảnh 2 lỗi, ảnh 3 mất phản hồi; gửi lại chỉ gửi hai ảnh đó, cùng mã nên không trùng', async () => {
  const stored = new Map<string, string>(), tries: string[] = []
  const items: PhotoItem<string>[] = ['a', 'b', 'c'].map(x => ({ id: `id-${x}`, name: 'anh.jpg', file: x, state: 'waiting' }))
  let round = 1
  const send = async (i: PhotoItem<string>) => {
    tries.push(i.file)
    if (round === 1 && i.file === 'b') throw new PhotoRefused('Ảnh quá lớn')
    stored.set(i.id, i.file)
    if (round === 1 && i.file === 'c') throw new Error('mất kết nối')
  }
  const first = await sendPhotos(items, send, () => {})
  assert.deepEqual(first.map(i => i.state), ['done', 'failed', 'unknown'])
  round = 2; tries.length = 0
  const second = await sendPhotos(first, send, () => {})
  assert.deepEqual(tries, ['b', 'c'])
  assert.equal(notSent(second).length, 0)
  assert.deepEqual([...stored.values()].sort(), ['a', 'b', 'c'])
})
