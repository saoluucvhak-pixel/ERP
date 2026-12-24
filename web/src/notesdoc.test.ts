import assert from 'node:assert/strict'
import { test } from 'node:test'
import { arrangePackage } from './notesdoc.ts'

const n = (section: string) => ({ section })
const r = (code: string) => ({ code })
const show = (d: ReturnType<typeof arrangePackage<{ code: string }, { section: string }>>) => d.notes.map(p => [p.part, ...p.items.map(i => (i.run ? i.run.code : i.narrative.section))])

test('trọn bộ: báo cáo chính theo thứ tự mẫu, bảng B09 nằm đúng phần của bản thuyết minh', () => {
  const d = arrangePackage([r('B09-DN-V9'), r('B03-DN'), r('B09-DN-VII'), r('B01-DN'), r('B09-DN-V'), r('B02-DN')], [n('IX'), n('V.9'), n('I.10'), n('I.2'), n('V.2'), n('VIII.1')])
  assert.deepEqual(d.statements.map(x => x.code), ['B01-DN', 'B02-DN', 'B03-DN'])
  assert.deepEqual(show(d), [['I', 'I.2', 'I.10'], ['V', 'B09-DN-V', 'V.2', 'V.9', 'B09-DN-V9'], ['VII', 'B09-DN-VII'], ['VIII', 'VIII.1'], ['IX', 'IX']])
})
test('trọn bộ: mẫu TT133, mẫu quản trị và đề mục lạ không bị rơi mất', () => {
  const d = arrangePackage([r('B09-DNNKLT-V-BD'), r('B09-DNN-VI'), r('F01-DNN'), r('B01B-DNN'), r('KT-01'), r('B09-DN')], [n('Phụ lục')])
  assert.deepEqual(d.statements.map(x => x.code), ['B01B-DNN', 'F01-DNN', 'KT-01'])
  assert.deepEqual(show(d), [['V', 'B09-DNNKLT-V-BD'], ['VI', 'B09-DNN-VI'], ['', 'B09-DN', 'Phụ lục']])
})
