import type { ReactNode } from 'react'
import { PRODUCT_NAME } from './brand'
import { PrintedAt } from './printedat'
import { sheetStyle, type PrintData } from './printdata'
import type { PrintLayout, PrintSigner } from './printlayout'

export const Signs = ({ signers }: { signers: PrintSigner[] }) => <div className="signs">{signers.map((s, i) => <div key={i}><b>{s.title}</b>{s.note.split('\n').filter(Boolean).map(x => <div key={x}><i>({x})</i></div>)}</div>)}</div>

export function LegalHead({ company, layout, logo }: { company: PrintData['facts']['company']; layout: PrintLayout; logo: string | null }) {
  const text = <div><b>{company.name}</b>
    {layout.showAddress && company.address && <div>Địa chỉ: {company.address}</div>}
    {layout.showTaxCode && company.taxCode && <div>Mã số thuế: {company.taxCode}</div>}</div>
  return logo ? <div className="with-logo"><img src={logo} alt="" />{text}</div> : text
}

/**
 * Khung chung của chứng từ in: pháp nhân, tiêu đề, nội dung, ô ký, chân trang, số liên. Mẫu công ty chỉ đổi được phần này; số liệu nằm ở `children`.
 * `note` là câu nói rõ mẫu chưa đối chiếu với mẫu nào; luôn in, mẫu công ty không bỏ được.
 */
export function PrintDoc({ data, title, sub, stamp, signers, note, children }: { data: PrintData; title: string; sub?: ReactNode; stamp?: string; signers: PrintSigner[]; note: string; children: ReactNode }) {
  const { layout } = data
  return <>{Array.from({ length: layout.copies }, (_, i) => <div key={i} className={`copy ${layout.color}`} style={sheetStyle(layout, layout.orientation === 'landscape' ? 'landscape' : 'portrait')}>
    <LegalHead company={data.facts.company} layout={layout} logo={data.logo} />
    <h1>{title}</h1>
    {sub}
    {layout.copies > 1 && <div className="center">Liên {i + 1}</div>}
    {stamp && <div className="center" style={{ marginTop: 6 }}><span className="stamp">{stamp}</span></div>}
    {children}
    <div className="close"><Signs signers={layout.signers ?? signers} />
    <div className="foot">
      {layout.footer && <div>{layout.footer}</div>}
      Mẫu in nội bộ {PRODUCT_NAME}, {note}. In lúc <PrintedAt />.
      {data.legacy && ' Tên đơn vị, đối tượng, tài khoản lấy theo danh mục hiện nay vì chứng từ có trước khi phần mềm lưu thông tin in.'}
    </div></div>
  </div>)}</>
}
