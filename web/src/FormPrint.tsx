import { useState } from 'react'
import { ErrorBox } from './common'
import { FormDoc } from './FormDoc'
import type { Filled } from './formfill'
import { today } from './money'
import { PrintJob } from './print'
import { loadForm } from './printdata'
import { templateKind, voucherForm } from './voucherforms'

/** In một mẫu chứng từ Phụ lục I. Số liệu đọc từ máy chủ ngay lúc in; `load` không khai thì in mẫu trống. */
export function FormJob({ no, date, load, onDone }: { no: string; /** Ngày lập, quyết định chế độ và mẫu công ty áp dụng. */ date: string; load?: () => Filled | Promise<Filled>; onDone: () => void }) {
  const form = voucherForm(no)
  return <PrintJob onDone={onDone} label={`${form.title}, mẫu ${no}`} load={async () => { const [data, fill] = await Promise.all([loadForm(templateKind(no), date), load?.()]); return { data, fill } }}>
    {({ data, fill }) => <FormDoc no={no} data={data} fill={fill} stamp={fill?.stamp} extra={fill?.warn && <p><i>{fill.warn}</i></p>} />}</PrintJob>
}

/** Nút in một mẫu. Lỗi của `load` hiện ở khung chờ in, cho thử lại. */
export function FormButton({ no, date, label, load, disabled }: { no: string; date: string; label: string; load: () => Filled | Promise<Filled>; disabled?: boolean }) {
  const [on, setOn] = useState(false)
  return <>
    <button disabled={disabled || on} title={`${voucherForm(no).title}, trình bày theo mẫu ${no}`} onClick={() => setOn(true)}>{label}</button>
    {on && <FormJob no={no} date={date} load={load} onDone={() => setOn(false)} />}
  </>
}

/** In bảng theo tháng: chọn tháng rồi in. */
export function MonthForm({ no, label, load }: { no: string; label: string; load: (month: string) => Promise<Filled> }) {
  const [month, setMonth] = useState(() => today().slice(0, 7)), ok = /^\d{4}-\d{2}$/.test(month)
  return <><label>Tháng<input type="month" value={month} onChange={e => setMonth(e.target.value)} /></label>
    {!ok && <ErrorBox error={new Error('Chọn tháng cần in.')} />}
    <span style={{ alignSelf: 'flex-end' }}><FormButton no={no} date={`${month}-01`} label={label} disabled={!ok} load={() => load(`${month}-01`)} /></span></>
}
