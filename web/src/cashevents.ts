/** Nghiệp vụ của phiếu thu, chi, báo Có, báo Nợ: mỗi nghiệp vụ ứng với một quy tắc hạch toán mẫu. */
export const CASH_EVENTS: Record<string, { value: string; label: string; needsPartner: boolean; needsCounter: boolean }[]> = {
  CR: [{ value: 'CUSTOMER_RECEIPT', label: 'Thu tiền khách hàng', needsPartner: true, needsCounter: false }],
  BR: [{ value: 'CUSTOMER_RECEIPT', label: 'Khách hàng chuyển khoản', needsPartner: true, needsCounter: false }],
  CP: [{ value: 'EXPENSE', label: 'Chi phí', needsPartner: false, needsCounter: true },
       { value: 'SUPPLIER_PAYMENT', label: 'Trả nhà cung cấp', needsPartner: true, needsCounter: false }],
  BP: [{ value: 'SUPPLIER_PAYMENT', label: 'Trả nhà cung cấp', needsPartner: true, needsCounter: false },
       { value: 'INTERNAL_TRANSFER', label: 'Chuyển tiền nội bộ', needsPartner: false, needsCounter: true }],
}
export const eventLabel = (documentType: string, event: string) => CASH_EVENTS[documentType]?.find(e => e.value === event)?.label ?? event
