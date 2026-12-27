#!/usr/bin/env python3
"""Kiểm tra file tmdt-profile.json trước khi soạn chính sách và tạo hồ sơ.

Cách dùng:
    python3 validate_profile.py tmdt-profile.json

Mã thoát: 0 nếu không thiếu mục bắt buộc, 2 nếu thiếu hoặc sai, 1 nếu không đọc được file.
"""
import json
import re
import sys
from pathlib import Path

COMMON = ["sellerType", "legalName", "domainName", "baseUrl", "taxCode", "address",
          "representativeName", "contactPhone", "contactEmail", "ispName",
          "goodsDescription", "launchDate"]
BUSINESS = ["businessLicenseNo", "licenseIssueDate", "licenseIssuePlace",
            "representativeTitle", "issueNo", "issueDate"]
# Trang Sở đã yêu cầu trên thực tế (xem references/chuan-bi-website.md).
ROUTES_REQUIRED = ["privacy", "complaint", "price", "payment", "returnService", "terms", "support"]
# Ít nhất một trong hai cách: tách giao nhận/bảo hành, hoặc gộp trong returnService.
ROUTES_RECOMMENDED = ["delivery", "warranty", "about", "rights"]

DATE = re.compile(r"^\d{2}/\d{2}/\d{4}$")


def check(p: dict):
    missing, errors, warnings = [], [], []

    seller = p.get("sellerType")
    if seller not in ("ca-nhan", "doanh-nghiep"):
        errors.append('sellerType phải là "ca-nhan" hoặc "doanh-nghiep"')

    fields = COMMON + (BUSINESS if seller == "doanh-nghiep" else [])
    for f in fields:
        if p.get(f) in (None, "", []):
            missing.append(f)

    tax = re.sub(r"\s", "", str(p.get("taxCode", "")))
    if tax and not re.fullmatch(r"\d{10}(-\d{3})?|\d{12}", tax):
        errors.append(f"taxCode '{tax}' không phải 10 số, 10 số + '-xxx', hoặc 12 số (CCCD)")

    email = str(p.get("contactEmail", ""))
    if email and not re.fullmatch(r"[^@\s]+@[^@\s]+\.[^@\s]+", email):
        errors.append(f"contactEmail '{email}' không hợp lệ")

    phone = re.sub(r"[\s.\-]", "", str(p.get("contactPhone", "")))
    if phone and not re.fullmatch(r"(\+84|0)\d{9,10}", phone):
        errors.append(f"contactPhone '{p.get('contactPhone')}' không giống số điện thoại Việt Nam")

    base = str(p.get("baseUrl", ""))
    dom = str(p.get("domainName", ""))
    if base and not base.startswith("https://"):
        errors.append("baseUrl nên bắt đầu bằng https://")
    if dom and ("://" in dom or "/" in dom):
        errors.append("domainName chỉ ghi tên miền, ví dụ example.vn (form online.gov.vn cũng yêu cầu như vậy)")
    if base and dom and dom not in base:
        warnings.append("baseUrl không chứa domainName, kiểm tra lại")

    for f in ("launchDate", "issueDate", "licenseIssueDate"):
        v = p.get(f)
        if v and not DATE.match(str(v)):
            errors.append(f"{f} '{v}' phải có dạng dd/mm/yyyy")

    if "vatIncludedInPrice" not in p:
        warnings.append("Chưa ghi vatIncludedInPrice: trang giá cần nói rõ đã gồm VAT hay chưa")

    bank = p.get("bankAccount") or {}
    if not (bank.get("bank") and bank.get("number")):
        warnings.append("Chưa có bankAccount: chính sách thanh toán cần tài khoản nhận tiền")

    routes = p.get("policyRoutes") or {}
    for r in ROUTES_REQUIRED:
        if not routes.get(r):
            missing.append(f"policyRoutes.{r}")
    if not (routes.get("delivery") or routes.get("returnService")):
        missing.append("policyRoutes.delivery (hoặc gộp giao nhận trong returnService)")
    for r in ROUTES_RECOMMENDED:
        if not routes.get(r):
            warnings.append(f"Nên có policyRoutes.{r}")
    for k, v in routes.items():
        if v and not str(v).startswith("/"):
            errors.append(f"policyRoutes.{k} '{v}' phải bắt đầu bằng /")

    return missing, errors, warnings


def main() -> int:
    if len(sys.argv) != 2:
        print(__doc__)
        return 1
    path = Path(sys.argv[1])
    try:
        profile = json.loads(path.read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError) as e:
        print(f"Không đọc được {path}: {e}")
        return 1

    missing, errors, warnings = check(profile)
    for m in missing:
        print(f"THIẾU  {m}")
    for e in errors:
        print(f"SAI    {e}")
    for w in warnings:
        print(f"LƯU Ý  {w}")
    ok = not missing and not errors
    print("KẾT QUẢ: đạt" if ok else f"KẾT QUẢ: chưa đạt ({len(missing)} thiếu, {len(errors)} sai)")
    return 0 if ok else 2


if __name__ == "__main__":
    sys.exit(main())
