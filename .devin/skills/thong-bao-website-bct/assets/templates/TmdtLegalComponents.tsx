import React from "react";

export interface TmdtLegalProfile {
  legalName: string;
  brandName?: string;
  taxCode: string;
  businessLicenseNo: string;
  licenseIssueDate: string;
  licenseIssuePlace: string;
  address: string;
  representativeName: string;
  representativeTitle?: string;
  contactPhone: string;
  contactEmail: string;
  workingHours?: string;
  bctApprovalUrl?: string;
  bctApprovalType?: "notified" | "registered";
}

export const MANDATORY_DISCLOSURE_LINKS = [
  { href: "/chinh-sach-bao-mat", label: "Chính sách bảo mật" },
  { href: "/quyen-va-nghia-vu-cua-cac-ben", label: "Quyền và nghĩa vụ của các bên" },
  { href: "/co-che-giai-quyet-khieu-nai", label: "Cơ chế giải quyết khiếu nại" },
  { href: "/chinh-sach-gia", label: "Chính sách giá" },
  { href: "/chinh-sach-thanh-toan", label: "Chính sách thanh toán" },
  { href: "/dieu-kien-cung-cap-dich-vu", label: "Điều kiện cung cấp dịch vụ" },
  { href: "/chinh-sach-hoan-tien-cham-dut-dich-vu", label: "Giao hàng, chấm dứt & hoàn tiền" },
  { href: "/ho-tro-truc-tuyen", label: "Hỗ trợ trực tuyến" },
  { href: "/dieu-khoan", label: "Điều khoản sử dụng" },
] as const;

function isOfficialGovUrl(url?: string): boolean {
  if (!url) return false;
  try {
    const u = new URL(url);
    return (u.protocol === "http:" || u.protocol === "https:") &&
      (u.hostname === "online.gov.vn" || u.hostname.endsWith(".online.gov.vn"));
  } catch {
    return false;
  }
}

export function TmdtLegalFooter({ profile }: { profile: TmdtLegalProfile }) {
  const verified = isOfficialGovUrl(profile.bctApprovalUrl);
  return (
    <footer aria-label="Thông tin pháp lý thương mại điện tử" className="border-t border-slate-800 bg-slate-950 text-slate-300">
      <div className="mx-auto grid max-w-7xl grid-cols-1 gap-8 px-4 py-10 md:grid-cols-12">
        <div className="space-y-2 md:col-span-7">
          <h2 className="text-base font-bold uppercase text-white">{profile.legalName}</h2>
          <p className="text-sm">
            <b>MSDN/MST:</b> {profile.businessLicenseNo || profile.taxCode} - Cấp lần đầu ngày {profile.licenseIssueDate} tại {profile.licenseIssuePlace}
          </p>
          <p className="text-sm"><b>Địa chỉ trụ sở:</b> {profile.address}</p>
          <p className="text-sm">
            <b>Người đại diện theo pháp luật:</b> {profile.representativeName}
            {profile.representativeTitle ? ` (${profile.representativeTitle})` : ""}
          </p>
          <p className="text-sm">
            <b>Hotline:</b> <a href={`tel:${profile.contactPhone.replace(/\s+/g, "")}`} className="underline">{profile.contactPhone}</a>
            {" | "}
            <b>Email:</b> <a href={`mailto:${profile.contactEmail}`} className="underline">{profile.contactEmail}</a>
          </p>
        </div>

        <div className="space-y-2 md:col-span-5">
          <h3 className="text-sm font-semibold uppercase text-white">Chính sách &amp; Quy định</h3>
          <ul className="grid grid-cols-1 gap-1.5 text-sm sm:grid-cols-2">
            {MANDATORY_DISCLOSURE_LINKS.map((item) => (
              <li key={item.href}>
                <a href={item.href} className="hover:text-white hover:underline">{item.label}</a>
              </li>
            ))}
          </ul>
          {verified && profile.bctApprovalUrl && (
            <div className="pt-3">
              <a
                href={profile.bctApprovalUrl}
                target="_blank"
                rel="noopener noreferrer"
                className="inline-block rounded border border-emerald-500/40 bg-emerald-950/60 px-3 py-1.5 text-xs font-medium text-emerald-200"
              >
                {profile.bctApprovalType === "registered" ? "Đã đăng ký Bộ Công Thương" : "Đã thông báo Bộ Công Thương"}
              </a>
            </div>
          )}
        </div>
      </div>
    </footer>
  );
}

/**
 * Ô tích xác nhận đồng ý điều khoản bắt buộc tại giao diện đặt mua (Điều 12 Luật TMĐT 2025).
 * Mặc định chưa tích; nút Đặt hàng/Thanh toán phải disabled khi checked === false.
 */
export function OrderConsentCheckbox({
  checked,
  onChange,
}: {
  checked: boolean;
  onChange: (value: boolean) => void;
}) {
  return (
    <label className="flex cursor-pointer items-start gap-2.5 text-sm leading-relaxed text-slate-200">
      <input
        type="checkbox"
        required
        checked={checked}
        onChange={(e) => onChange(e.target.checked)}
        className="mt-1 h-4 w-4 shrink-0 accent-blue-600"
      />
      <span>
        Tôi đã đọc, rà soát thông tin đơn hàng và đồng ý với{" "}
        <a href="/dieu-khoan" target="_blank" rel="noopener noreferrer" className="text-sky-400 underline">Điều khoản sử dụng</a>,{" "}
        <a href="/chinh-sach-gia" target="_blank" rel="noopener noreferrer" className="text-sky-400 underline">Chính sách giá</a>,{" "}
        <a href="/chinh-sach-hoan-tien-cham-dut-dich-vu" target="_blank" rel="noopener noreferrer" className="text-sky-400 underline">Chính sách hoàn tiền &amp; chấm dứt dịch vụ</a>{" "}
        và{" "}
        <a href="/quyen-va-nghia-vu-cua-cac-ben" target="_blank" rel="noopener noreferrer" className="text-sky-400 underline">Quyền và nghĩa vụ của các bên</a>.
      </span>
    </label>
  );
}
