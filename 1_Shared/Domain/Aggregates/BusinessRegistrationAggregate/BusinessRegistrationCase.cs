using VanAn.Shared.Domain.Common;

namespace VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate
{
    /// <summary>
    /// Business Registration Automation (SRS v1.0 §3.2): case hồ sơ đăng ký kinh doanh
    /// do đội dịch vụ xử lý qua sysadmin console — thành lập mới hoặc thay đổi ĐKDN/ĐKHKD/ĐKHTX.
    ///
    /// PG-only (Gateway source of truth) — Ignore trong ShopERPDbContext (precedent TenantClaimRequest).
    /// TenantId = LinkedTenantId nếu case gắn tenant (amendment/post-issuance),
    /// ngược lại platform pseudo-tenant PlatformIds.PlatformTenant (…c1e1) — KHÔNG FK Tenants.
    ///
    /// Timeline: CaseStatusHistory append-only LUÔN-GHI (audit correction C1 —
    /// AuditTrailService toggle-dependent, không dùng làm timeline chính).
    ///
    /// Module boundary (SRS §3.11 — extraction-ready, không tách deploy):
    /// aggregate KHÔNG navigation property sang aggregate khác — link bằng Guid
    /// thuần (LinkedTenantId, CaseDocument.DocumentId...); mọi integration ngoài
    /// module đi qua interface seam inject ở tầng service.
    /// </summary>
    public class BusinessRegistrationCase : AggregateRoot
    {
        public enum CaseKind
        {
            NewRegistration = 0,
            Amendment = 1
        }

        public enum LegalForm
        {
            TnhhOneMember = 0,
            TnhhMultiMember = 1,
            JointStock = 2,
            PrivateEnterprise = 3,
            HouseholdBusiness = 4,  // HKD — đăng ký cấp xã, Mẫu 01 TT 68/2025
            Cooperative = 5         // HTX — Luật HTX 2023 + NĐ 295/2026 [G10]
        }

        public enum CaseStatus
        {
            Draft = 0,               // đang nhập profile
            CollectingDocs = 1,      // chờ giấy tờ
            DocsReady = 2,           // đủ checklist + OCR đã review
            PackGenerated = 3,       // đã sinh bộ hồ sơ
            ReadyToSubmit = 4,       // đã giao gói cho chủ hộ/đội nộp
            OwnerSubmitted = 5,      // đã nộp cổng/cơ quan
            SupplementRequested = 6, // cơ quan yêu cầu sửa đổi/bổ sung
            Issued = 7,              // đã có GCNĐKDN/GCNHKD/MST
            Completed = 8,           // hậu kiểm xong (terminal)
            Withdrawn = 9,           // khách rút (terminal)
            Rejected = 10            // cơ quan từ chối hẳn (terminal)
        }

        /// <summary>Ai nộp hồ sơ: đội dịch vụ (có giấy ủy quyền) / chủ hộ tự nộp.</summary>
        public enum SubmissionMode
        {
            Service = 0,
            Owner = 1
        }

        public CaseKind Kind { get; private set; }
        public LegalForm Form { get; private set; }
        public CaseStatus Status { get; private set; } = CaseStatus.Draft;
        public SubmissionMode SubMode { get; private set; }

        /// <summary>Per-case email alias — email liên hệ trên cổng ĐKKD → mail phản hồi rơi vào case (SRS §3.10).</summary>
        public string? CaseMailAlias { get; private set; }
        /// <summary>Mã hồ sơ cổng trả về — match mail chính xác khi alias fail.</summary>
        public string? PortalDossierRef { get; private set; }
        /// <summary>Tenant liên kết (amendment hoặc post-issuance). Null = case platform-level.</summary>
        public Guid? LinkedTenantId { get; private set; }

        /// <summary>Profile có cấu trúc: tên DN ×3 phương án, trụ sở, vốn ĐL, VSIC[], ĐDPL, AmendmentType[]...</summary>
        public string ProfileJson { get; private set; } = "{}";
        public string? DossierVersionNote { get; private set; }

        public DateTime? SubmittedAt { get; private set; }
        public DateTime? IssuedAt { get; private set; }
        public string? IssuedTaxCode { get; private set; }
        public string? IssuedGcnUrl { get; private set; }
        public string? CloseReason { get; private set; }

        private BusinessRegistrationCase() { }

        /// <summary>
        /// Tạo case mới. TenantId = linkedTenantId ?? platform pseudo-tenant (…c1e1).
        /// Amendment bắt buộc linkedTenantId (tenant hiện có cần điều chỉnh).
        /// </summary>
        public static BusinessRegistrationCase Create(
            CaseKind kind, LegalForm form, SubmissionMode subMode,
            Guid? linkedTenantId = null, string? createdBy = null)
        {
            if (kind == CaseKind.Amendment && linkedTenantId == null)
                throw new ArgumentException("Amendment case requires LinkedTenantId.", nameof(linkedTenantId));

            var c = new BusinessRegistrationCase
            {
                Kind = kind,
                Form = form,
                SubMode = subMode,
                LinkedTenantId = linkedTenantId
            };
            c.SetTenantId(linkedTenantId.HasValue
                ? new TenantId(linkedTenantId.Value)
                : new TenantId(PlatformIds.PlatformTenant));
            if (createdBy != null) c.UpdatedBy = createdBy;
            return c;
        }

        // ── Transition matrix (SRS §3.2) ─────────────────────────────────────
        // Draft → CollectingDocs → DocsReady → PackGenerated → ReadyToSubmit
        //   → OwnerSubmitted → Issued → Completed
        // SupplementRequested ⇄ {CollectingDocs, PackGenerated}
        // Withdrawn từ mọi pre-terminal; Rejected chỉ từ {OwnerSubmitted, SupplementRequested}
        private static readonly HashSet<(CaseStatus From, CaseStatus To)> Allowed = new()
        {
            (CaseStatus.Draft, CaseStatus.CollectingDocs),
            (CaseStatus.Draft, CaseStatus.Withdrawn),
            (CaseStatus.CollectingDocs, CaseStatus.DocsReady),
            (CaseStatus.CollectingDocs, CaseStatus.Withdrawn),
            (CaseStatus.DocsReady, CaseStatus.PackGenerated),
            (CaseStatus.DocsReady, CaseStatus.CollectingDocs),
            (CaseStatus.DocsReady, CaseStatus.Withdrawn),
            (CaseStatus.PackGenerated, CaseStatus.ReadyToSubmit),
            (CaseStatus.PackGenerated, CaseStatus.DocsReady),
            (CaseStatus.PackGenerated, CaseStatus.Withdrawn),
            (CaseStatus.ReadyToSubmit, CaseStatus.OwnerSubmitted),
            (CaseStatus.ReadyToSubmit, CaseStatus.PackGenerated),
            (CaseStatus.ReadyToSubmit, CaseStatus.Withdrawn),
            (CaseStatus.OwnerSubmitted, CaseStatus.SupplementRequested),
            (CaseStatus.OwnerSubmitted, CaseStatus.Issued),
            (CaseStatus.OwnerSubmitted, CaseStatus.Rejected),
            (CaseStatus.OwnerSubmitted, CaseStatus.Withdrawn),
            (CaseStatus.SupplementRequested, CaseStatus.CollectingDocs),
            (CaseStatus.SupplementRequested, CaseStatus.PackGenerated),
            (CaseStatus.SupplementRequested, CaseStatus.Rejected),
            (CaseStatus.SupplementRequested, CaseStatus.Withdrawn),
            (CaseStatus.Issued, CaseStatus.Completed)
        };

        public bool IsTerminal() =>
            Status is CaseStatus.Completed or CaseStatus.Withdrawn or CaseStatus.Rejected;

        public bool CanTransitionTo(CaseStatus next) => Allowed.Contains((Status, next));

        /// <summary>
        /// Transition + trả về CaseStatusHistory row (service Add() vào DbSet).
        /// Withdrawn/Rejected BẮT BUỘC reason. OwnerSubmitted tự stamp SubmittedAt.
        /// </summary>
        public CaseStatusHistory TransitionTo(
            CaseStatus next, string? note = null, Guid? byUserId = null,
            string? closeReason = null, string source = "manual")
        {
            if (IsTerminal())
                throw new InvalidOperationException($"Case is terminal ({Status}) — no further transitions.");
            if (!CanTransitionTo(next))
                throw new InvalidOperationException($"Invalid transition {Status} → {next}.");

            if (next is CaseStatus.Withdrawn or CaseStatus.Rejected)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(closeReason);
                CloseReason = closeReason;
            }
            if (next == CaseStatus.OwnerSubmitted) SubmittedAt = DateTime.UtcNow;
            if (next == CaseStatus.SupplementRequested) DossierVersionNote = note;

            var history = CaseStatusHistory.Record(this, Status, next, byUserId, note, source);
            Status = next;
            UpdateAudit();
            return history;
        }

        /// <summary>Ghi kết quả cấp GCN/MST — gọi cùng transition → Issued.</summary>
        public void RecordIssuance(string taxCode, string? gcnUrl = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(taxCode);
            IssuedTaxCode = taxCode;
            IssuedGcnUrl = gcnUrl;
            IssuedAt = DateTime.UtcNow;
            UpdateAudit();
        }

        /// <summary>BR-3: đánh dấu version pack đã sinh ("v1","v2"… — pack cũ append-only).</summary>
        public void MarkDossierVersion(string versionNote)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(versionNote);
            DossierVersionNote = versionNote;
            UpdateAudit();
        }

        /// <summary>Sinh/lưu per-case mail alias theo provider active (BR-5).</summary>
        public void SetMailAlias(string alias)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(alias);
            CaseMailAlias = alias;
            UpdateAudit();
        }

        public void SetPortalDossierRef(string? dossierRef)
        {
            PortalDossierRef = dossierRef;
            UpdateAudit();
        }

        /// <summary>Link tenant sau post-issuance — TenantId chuyển pseudo → tenant thật.</summary>
        public void LinkTenant(Guid tenantId)
        {
            if (tenantId == Guid.Empty)
                throw new ArgumentException("TenantId cannot be empty.", nameof(tenantId));
            LinkedTenantId = tenantId;
            SetTenantId(new TenantId(tenantId));
            UpdateAudit();
        }

        public void UpdateProfileJson(string profileJson)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(profileJson);
            if (IsTerminal())
                throw new InvalidOperationException("Cannot update profile on terminal case.");
            ProfileJson = profileJson;
            UpdateAudit();
        }

        // ── BR-6: checklist hậu kiểm (FR-12) ────────────────────────────────

        /// <summary>JSON array các item checklist đã tick — nguồn items = strategy PostIssueChecklist.</summary>
        public string ChecklistDoneJson { get; private set; } = "[]";

        /// <summary>Computed (Ignore trong EF) — danh sách item đã hoàn thành.</summary>
        public IReadOnlyList<string> ChecklistDone
            => System.Text.Json.JsonSerializer.Deserialize<List<string>>(ChecklistDoneJson)
               ?? new List<string>();

        public void MarkChecklistDone(string item)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(item);
            if (Status != CaseStatus.Issued)
                throw new InvalidOperationException(
                    $"Checklist hậu kiểm chỉ tick khi case Issued (hiện {Status}).");
            var done = new List<string>(ChecklistDone);
            if (done.Contains(item)) return; // idempotent
            done.Add(item);
            ChecklistDoneJson = System.Text.Json.JsonSerializer.Serialize(done);
            UpdateAudit();
        }
    }

    /// <summary>
    /// Thành viên góp vốn / cổ đông sáng lập / CSHL / chủ hộ / thành viên hộ gia đình / thành viên HTX.
    /// PII: chỉ lưu số CCCD trong DB; ảnh ở R2 (DocKey).
    /// </summary>
    public class CaseMember : BaseEntity
    {
        public Guid CaseId { get; private set; }
        public string FullName { get; private set; } = string.Empty;
        public string? CccdNumber { get; private set; }
        public string? Address { get; private set; }
        public decimal? CapitalShare { get; private set; }
        public decimal? SharePercent { get; private set; }
        public bool IsLegalRepresentative { get; private set; }
        public bool IsBeneficialOwner { get; private set; }
        public string? CccdFrontDocKey { get; private set; }
        public string? CccdBackDocKey { get; private set; }

        // BR-9 Phase 2: person-block fields cổng ĐKKD yêu cầu (nullable — nhập dần).
        public DateTime? DateOfBirth { get; private set; }
        public string? Gender { get; private set; }              // "M" | "F"
        public string? Phone { get; private set; }
        public string? Email { get; private set; }
        public string? Ward { get; private set; }              // phường/xã thường trú
        public string? City { get; private set; }              // tỉnh/TP thường trú

        private CaseMember() { }

        public static CaseMember Create(
            BusinessRegistrationCase parent, string fullName,
            bool isLegalRepresentative = false, bool isBeneficialOwner = false)
        {
            ArgumentNullException.ThrowIfNull(parent);
            ArgumentException.ThrowIfNullOrWhiteSpace(fullName);

            var m = new CaseMember
            {
                CaseId = parent.Id,
                FullName = fullName,
                IsLegalRepresentative = isLegalRepresentative,
                IsBeneficialOwner = isBeneficialOwner
            };
            m.SetTenantId(parent.TenantId);
            return m;
        }

        public void Update(string fullName, string? cccdNumber, string? address,
            decimal? capitalShare, decimal? sharePercent,
            bool isLegalRepresentative, bool isBeneficialOwner)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(fullName);
            FullName = fullName;
            CccdNumber = cccdNumber;
            Address = address;
            CapitalShare = capitalShare;
            SharePercent = sharePercent;
            IsLegalRepresentative = isLegalRepresentative;
            IsBeneficialOwner = isBeneficialOwner;
            UpdateAudit();
        }

        public void SetCccdDocs(string? frontKey, string? backKey)
        {
            CccdFrontDocKey = frontKey;
            CccdBackDocKey = backKey;
            UpdateAudit();
        }

        public void UpdatePersonDetails(DateTime? dateOfBirth, string? gender,
            string? phone, string? email, string? ward, string? city)
        {
            if (gender is not null && gender is not ("M" or "F"))
                throw new ArgumentException("Gender chỉ nhận 'M' hoặc 'F'.", nameof(gender));
            DateOfBirth = dateOfBirth;
            Gender = gender;
            Phone = phone;
            Email = email;
            Ward = ward;
            City = city;
            UpdateAudit();
        }
    }

    /// <summary>
    /// Giấy tờ intake + mail gốc (.eml) + kết quả OCR. R2Key → presigned khi đọc.
    /// Retention: xóa khi case Completed + 90 ngày [G4] — job ở BR-6.
    /// </summary>
    public class CaseDocument : BaseEntity
    {
        public Guid CaseId { get; private set; }
        /// <summary>cccd_front|cccd_back|gpdk_old|gpdk_issued|lease|minutes|auth_letter|quyen_dia_diem|chuong_trinh_hd|email|other</summary>
        public string DocKind { get; private set; } = string.Empty;
        public string R2Key { get; private set; } = string.Empty;
        public string? ExtractedJson { get; private set; }
        public bool VerifiedByAdmin { get; private set; }
        public Guid? VerifiedBy { get; private set; }
        public DateTime? VerifiedAt { get; private set; }

        private CaseDocument() { }

        public static CaseDocument Create(BusinessRegistrationCase parent, string docKind, string r2Key)
        {
            ArgumentNullException.ThrowIfNull(parent);
            ArgumentException.ThrowIfNullOrWhiteSpace(docKind);
            ArgumentException.ThrowIfNullOrWhiteSpace(r2Key);

            var d = new CaseDocument
            {
                CaseId = parent.Id,
                DocKind = docKind,
                R2Key = r2Key
            };
            d.SetTenantId(parent.TenantId);
            return d;
        }

        /// <summary>Lưu kết quả OCR — KHÔNG auto-verify (FR-03 human-review bắt buộc).</summary>
        public void SetExtraction(string extractedJson)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(extractedJson);
            ExtractedJson = extractedJson;
            UpdateAudit();
        }

        /// <summary>Sysadmin xác nhận dữ liệu OCR sau khi review.</summary>
        public void MarkVerified(Guid byUserId)
        {
            if (byUserId == Guid.Empty)
                throw new ArgumentException("VerifiedBy cannot be empty.", nameof(byUserId));
            VerifiedByAdmin = true;
            VerifiedBy = byUserId;
            VerifiedAt = DateTime.UtcNow;
            UpdateAudit();
        }

        public void Unverify()
        {
            VerifiedByAdmin = false;
            VerifiedBy = null;
            VerifiedAt = null;
            UpdateAudit();
        }

        /// <summary>BR-6 retention: soft-delete doc (PII minimization sau Completed +90d).</summary>
        public void SoftDelete()
        {
            IsDeleted = true;
            UpdateAudit();
        }
    }

    /// <summary>
    /// Timeline transition — append-only, LUÔN-GHI (không phụ thuộc AuditTrail toggle).
    /// Source: "manual" | "mail:{mailDocId}" | "system".
    /// </summary>
    public class CaseStatusHistory : BaseEntity
    {
        public Guid CaseId { get; private set; }
        public BusinessRegistrationCase.CaseStatus FromStatus { get; private set; }
        public BusinessRegistrationCase.CaseStatus ToStatus { get; private set; }
        public Guid? ByUserId { get; private set; }
        public DateTime At { get; private set; }
        public string? Note { get; private set; }
        public string Source { get; private set; } = "manual";

        private CaseStatusHistory() { }

        internal static CaseStatusHistory Record(
            BusinessRegistrationCase parent,
            BusinessRegistrationCase.CaseStatus from,
            BusinessRegistrationCase.CaseStatus to,
            Guid? byUserId, string? note, string source)
        {
            var h = new CaseStatusHistory
            {
                CaseId = parent.Id,
                FromStatus = from,
                ToStatus = to,
                ByUserId = byUserId,
                At = DateTime.UtcNow,
                Note = note,
                Source = source
            };
            h.SetTenantId(parent.TenantId);
            return h;
        }
    }
}
