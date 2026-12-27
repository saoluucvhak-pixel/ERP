/** Nhãn tài khoản mà công thức của bộ mẫu TT99, TT133 đi kèm có dùng. Lời giải nghĩa theo legal/TT99-2025/README.md và legal/TT133-2016/README.md. */
export const REPORT_TAGS: { tag: string; meaning: string; common: boolean }[] = [
  { tag: 'DH', meaning: 'phần dài hạn, kỳ hạn còn lại trên 12 tháng hoặc hơn một chu kỳ kinh doanh', common: true },
  { tag: 'TDT', meaning: 'tương đương tiền, kỳ hạn gốc không quá 3 tháng (chi tiết 1281, 1288)', common: true },
  { tag: 'HCSD', meaning: 'tiền bị hạn chế sử dụng; chỉ TT99, mẫu TT133 không có chỉ tiêu này', common: true },
  { tag: 'DGL', meaning: 'chênh lệch tỷ giá do đánh giá lại cuối kỳ (chi tiết của 515, 635)', common: true },
  { tag: 'TLTS', meaning: 'thanh lý, nhượng bán tài sản cố định (chi tiết của 711, 811)', common: true },
  { tag: 'LV', meaning: 'chi phí đi vay (635), lãi vay phải trả (335)', common: true },
  { tag: 'KH', meaning: 'tài khoản chi phí nhận khấu hao, dùng ở B03 gián tiếp, ngoài 6234, 6274, 6414, 6424', common: true },
  { tag: 'DT', meaning: 'khoản thuộc hoạt động đầu tư, tài chính, để B03 không xếp vào hoạt động kinh doanh', common: true },
  { tag: 'BDSDT', meaning: 'bán, thanh lý bất động sản đầu tư (511, 632); chỉ TT99', common: true },
  { tag: 'CV', meaning: 'khoản cho vay (chi tiết 1288); chỉ TT133', common: false },
  { tag: 'NO', meaning: 'cổ phiếu ưu đãi phân loại là nợ phải trả (chi tiết 41112, 4111)', common: false },
  { tag: 'HTM', meaning: 'dự phòng của khoản đầu tư nắm giữ đến ngày đáo hạn (chi tiết 2292)', common: false },
  { tag: 'BCC', meaning: 'hợp đồng hợp tác kinh doanh không đồng kiểm soát (chi tiết 2281, 2292)', common: false },
  { tag: 'SXDD', meaning: 'dự phòng cho chi phí sản xuất dở dang dài hạn (chi tiết 2294)', common: false },
  { tag: 'NHA, MAY, PTVT, CLN, KHAC', meaning: 'nhóm tài sản hữu hình, thuê tài chính (211, 212, 2141, 2142) cho các cột của B09', common: false },
  { tag: 'QSDD, QTG, SHCN, PM, KHAC', meaning: 'nhóm tài sản vô hình (213, 2143) cho các cột của B09', common: false },
  { tag: 'DV, XD, TCTG', meaning: 'doanh thu dịch vụ, xây dựng, trợ cấp trợ giá (511; DV dùng cả ở 632) trong B09', common: false },
  { tag: 'CKTM, GGHB, HBTL', meaning: 'chiết khấu thương mại, giảm giá, hàng bán bị trả lại (521) trong B09', common: false },
  { tag: 'LTG, LBDT, CTLN, TG, TTC, CKTT, DPDT, DPHTK', meaning: 'chi tiết 515, 635, 632 trong B09: lãi tiền gửi, lãi lỗ bán khoản đầu tư, cổ tức, tỷ giá đã thực hiện, trả chậm, chiết khấu thanh toán, dự phòng', common: false },
  { tag: 'XD_XL, XD_TBL, XD_TBK, XD_CC, XD_KH', meaning: 'cột của Sổ chi phí đầu tư xây dựng (chi tiết 241): xây lắp, thiết bị cần lắp, thiết bị không cần lắp, công cụ dụng cụ, chi phí khác', common: false },
]
export const tagMeaning = (tag: string) => REPORT_TAGS.find(t => t.tag.split(', ').includes(tag))?.meaning
/** "DH: phần dài hạn…; TDT: …" cho lời nhắc khi rê chuột. */
export const explainTags = (tags: readonly string[]) => tags.map(t => { const m = tagMeaning(t); return m ? `${t}: ${m}` : t }).join('\n')
