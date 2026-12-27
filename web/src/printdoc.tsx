import type { ReactNode } from 'react'
import { PRODUCT_NAME } from './brand'
import { PrintedAt } from './printedat'
import { sheetStyle, type PrintData } from './printdata'
import type { PrintLayout, PrintSigner } from './printlayout'

export const Signs = ({ signers }: { signers: PrintSigner[] }) => <div className="signs">{signers.map((s, i) => <div key={i}><b>{s.title}</b><br /><i>{s.note ? `(${s.note})` : ''}</i></div>)}</div>

export function LegalHead({ company, layout, logo, department }: { company: PrintData['facts']['company']; layout: PrintLayout; logo: string | null; /** Dòng "Bộ phận" của mẫu chứng từ. */ department?: string }) {
  const text = <div><b>{company.name}</b>
    {layout.showAddress && company.address && <div>Địa chỉ: {company.address}</div>}
    {layout.showTaxCode && company.taxCode && <div>Mã số thuế: {company.taxCode}</div>}
    {department && <div>{department}</div>}</div>
  return logo ? <div className="with-logo"><img src={logo} alt="" />{text}</div> : text
}

/**
 * Khung chung của chứng từ in: pháp nhân, tiêu đề, nội dung, ô ký, chân trang, số liên. Mẫu công ty chỉ đổi được phần này; số liệu nằm ở `children`.
 * `legal` là ký hiệu mẫu và văn bản ban hành ở góc phải; không có thì chân trang ghi rõ là mẫu nội bộ kèm `note`, mẫu công ty không bỏ được.
 */
export function PrintDoc({ data, title, sub, refs, legal, department, stamp, signers, note, before, tail, orientation, fontSize, children }: { data: PrintData; title: string; sub?: ReactNode; /** Số, tài khoản Nợ, Có ở bên phải tiêu đề. */ refs?: ReactNode[]; legal?: string[] | null; department?: string; stamp?: string
  signers: PrintSigner[]; note: string; /** Dòng ngay trên chỗ ký. */ before?: ReactNode; /** Các dòng dưới chỗ ký. */ tail?: ReactNode; orientation?: 'portrait' | 'landscape'; fontSize?: number; children: ReactNode }) {
  const { layout } = data, head = <LegalHead company={data.facts.company} layout={layout} logo={data.logo} department={department} />
  return <>{Array.from({ length: layout.copies }, (_, i) => <div key={i} className={`copy ${layout.color}`} style={sheetStyle(layout, orientation ?? (layout.orientation === 'landscape' ? 'landscape' : 'portrait'), fontSize)}>
    {legal ? <div className="legal">{head}<div><b>{legal[0]}</b>{legal.slice(1).map(x => <div key={x}><i>{x}</i></div>)}</div></div> : head}
    <div className={refs?.length ? 'heading' : undefined}><div><h1>{title}</h1>
      {sub}
      {layout.copies > 1 && <div className="center">Liên {i + 1}</div>}
      {stamp && <div className="center" style={{ marginTop: 6 }}><span className="stamp">{stamp}</span></div>}</div>
      {!!refs?.length && <div className="refs">{refs}</div>}</div>
    {children}
    <div className="close">{before}<Signs signers={layout.signers ?? signers} />
    {tail}
    <div className="foot">
      {layout.footer && <div>{layout.footer}</div>}
      {legal ? PRODUCT_NAME : `Mẫu in nội bộ ${PRODUCT_NAME}, ${note}`}. In lúc <PrintedAt />.
      {data.legacy && ' Tên đơn vị, đối tượng, tài khoản lấy theo danh mục hiện nay vì chứng từ có trước khi phần mềm lưu thông tin in.'}
    </div></div>
  </div>)}</>
}
