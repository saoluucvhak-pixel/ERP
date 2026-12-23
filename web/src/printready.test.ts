import test from 'node:test'
import assert from 'node:assert/strict'
import { waitUntilPrintable } from './printready.ts'

test('chỉ sẵn sàng in sau khi phông, hình tải xong và đã vẽ', async () => {
  let font = () => {}, img = () => {}
  const steps: string[] = []
  const doc = { fonts: { ready: new Promise<void>(r => { font = r }) }, querySelectorAll: () => [{ complete: true, addEventListener: () => assert.fail('hình đã tải không cần chờ') },
    { complete: false, addEventListener: (e: string, f: () => void) => { if (e === 'load') img = f } }] }
  const p = waitUntilPrintable(doc, f => { steps.push('frame'); f() }).then(() => steps.push('in'))
  const tick = () => new Promise(r => setTimeout(r, 5))
  await tick(); assert.deepEqual(steps, [])
  font(); await tick(); assert.deepEqual(steps, [])
  img(); await p
  assert.deepEqual(steps, ['frame', 'frame', 'in'])
})
