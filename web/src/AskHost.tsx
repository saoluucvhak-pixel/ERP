import { useEffect, useId, useRef, useState } from 'react'
import { askErrors, registerAskHost, type AskRequest } from './ask'
import { Modal } from './common'
import { MoneyInput } from './MoneyInput'
import { QtyInput } from './QtyInput'

/** Nơi hiện các hộp hỏi lý do, ngày, mật khẩu… (thay cho window.prompt). Đăng xuất hoặc hết phiên thì hộp đóng, thao tác coi như bị bỏ. */
export function AskHost() {
  const [req, setReq] = useState<AskRequest | null>(null)
  const open = useRef<AskRequest | null>(null)
  useEffect(() => {
    registerAskHost(r => { open.current?.resolve(null); open.current = r; setReq(r) })
    return () => { registerAskHost(null); open.current?.resolve(null); open.current = null }
  }, [])
  if (!req) return null
  const finish = (values: Record<string, string> | null) => { if (open.current === req) { open.current = null; setReq(null); req.resolve(values) } }
  return <AskDialog key={req.options.title + (req.options.fields ?? []).map(f => f.initial).join('|')} req={req} finish={finish} />
}

function AskDialog({ req, finish }: { req: AskRequest; finish: (v: Record<string, string> | null) => void }) {
  const { title, note, fields = [], ok = 'Đồng ý', cancel = 'Bỏ qua', danger } = req.options
  const [values, setValues] = useState<Record<string, string>>(() => Object.fromEntries(fields.map(f => [f.key, f.initial ?? ''])))
  const [touched, setTouched] = useState<Record<string, boolean>>({})
  const id = useId()
  const errors = askErrors(fields, values)
  const valid = Object.keys(errors).length === 0
  const submit = () => {
    if (!valid) { setTouched(Object.fromEntries(fields.map(f => [f.key, true]))); return }
    finish(Object.fromEntries(fields.map(f => [f.key, f.type === 'password' ? values[f.key] : values[f.key].trim()])))
  }
  return <Modal quick title={title} onClose={() => finish(null)} onSubmit={submit}
    footer={<><button onClick={() => finish(null)}>{cancel}</button><button className={danger ? 'danger' : 'primary'} disabled={!valid} onClick={submit}>{ok}</button></>}>
    {note && <p style={{ whiteSpace: 'pre-wrap' }}>{note}</p>}
    {fields.map(f => {
      const bad = touched[f.key] ? errors[f.key] : undefined
      const common = { value: values[f.key], 'aria-invalid': !!bad, 'aria-describedby': bad ? `${id}-${f.key}` : undefined, onBlur: () => setTouched(t => ({ ...t, [f.key]: true })) }
      const set = (v: string) => setValues(s => ({ ...s, [f.key]: v }))
      return <div key={f.key} style={{ marginBottom: 8 }}><label style={{ display: 'block' }}>{f.label}
        {f.type === 'textarea' ? <textarea rows={3} style={{ width: '100%' }} {...common} onChange={e => set(e.target.value)} />
          : f.type === 'money' || f.type === 'signed-money' ? <MoneyInput signed={f.type === 'signed-money'} {...common} onChange={e => set(e.target.value)} />
          : f.type === 'quantity' ? <QtyInput className="num" {...common} onChange={e => set(e.target.value)} />
          : <input type={f.type ?? 'text'} autoComplete={f.type === 'password' ? 'new-password' : 'off'} style={{ width: f.type === 'date' ? undefined : '100%' }} {...common} onChange={e => set(e.target.value)} />}</label>
        {bad && <small id={`${id}-${f.key}`} style={{ color: 'var(--danger)' }}>{bad}</small>}</div>
    })}
  </Modal>
}
