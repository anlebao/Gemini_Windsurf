// BR-9 Phase 3: VanAn Portal Filler — autofill form ĐKKD từ JSON portal-export.
// Chạy trong session user đã đăng nhập. Không lưu credential, không gửi dữ liệu đi đâu.
// Input contract: PortalExportDto (portalForm, fields{nameVi,street,charterVnd,phone,email},
// vsicCodes, legalRep, members[], docs[], warnings[]).
// Selector maps: docs/portal-maps/dn.json · htx.json (surveyed 2026-12-10).
// v3: htx/hkd per-page context-aware fill — wizard HTX = trang .aspx riêng (JS context
//     mất mỗi bước) nên payload lưu sessionStorage, mỗi lần chạy bookmarklet fill
//     đúng form đang hiển thị. dn giữ flow cũ (single-page async postback).
(function () {
    'use strict';
    var VERSION = '4';
    var STORE_KEY = 'vananFillData';
    var MEMBER_PTR_KEY = 'vananFillMemberIdx';

    function strip(s) {
        return (s || '').normalize('NFD').replace(/[̀-ͯ]/g, '')
            .replace(/đ/g, 'd').replace(/Đ/g, 'D').toLowerCase().trim();
    }

    function setVal(id, value, filled) {
        if (value === undefined || value === null || value === '') return false;
        var el = document.getElementById(id);
        if (!el) { filled.miss.push('#' + id); return false; }
        el.value = value;
        el.dispatchEvent(new Event('change', { bubbles: true }));
        el.dispatchEvent(new Event('input', { bubbles: true }));
        el.style.boxShadow = '0 0 0 2px #2e7d32';
        filled.ok.push('#' + id);
        return true;
    }

    function clickId(id, filled) {
        var el = document.getElementById(id);
        if (!el) { filled.miss.push('click #' + id); return false; }
        el.click();
        filled.ok.push('click #' + id);
        return true;
    }

    function checkId(id, filled) {
        var el = document.getElementById(id);
        if (!el) { filled.miss.push('check #' + id); return false; }
        if (!el.checked) el.click();
        filled.ok.push('check #' + id);
        return true;
    }

    function selectByText(id, text, filled) {
        if (!text) return false;
        var el = document.getElementById(id);
        if (!el) { filled.miss.push('#' + id); return false; }
        var want = strip(text), hit = null, multi = 0;
        for (var i = 0; i < el.options.length; i++) {
            var t = strip(el.options[i].text);
            if (t === want) { hit = el.options[i]; multi = 1; break; }
            if (want && (t.indexOf(want) >= 0 || want.indexOf(t) >= 0)) { hit = el.options[i]; multi++; }
        }
        if (!hit) { filled.miss.push('#' + id + ' (không có opsi ~ "' + text + '")'); return false; }
        if (multi > 1) { filled.miss.push('#' + id + ' (' + multi + ' opsi ~ "' + text + '" — chọn tay)'); return false; }
        el.value = hit.value;
        el.dispatchEvent(new Event('change', { bubbles: true }));
        el.style.boxShadow = '0 0 0 2px #2e7d32';
        filled.ok.push('#' + id + '=' + hit.text);
        return true;
    }

    // Tìm input theo mảnh id (grid rows WebForms: prefix + _{i}_ + field suffix).
    function findInput(containsAll) {
        var els = document.querySelectorAll('input,textarea,select');
        for (var i = 0; i < els.length; i++) {
            var id = els[i].id || '', ok = true;
            for (var j = 0; j < containsAll.length; j++)
                if (id.indexOf(containsAll[j]) < 0) { ok = false; break; }
            if (ok) return els[i];
        }
        return null;
    }

    // Địa chỉ VN "số nhà, đường, phường/xã, tỉnh" → tách street/ward/city.
    function splitAddress(addr) {
        var parts = (addr || '').split(',').map(function (s) { return s.trim(); }).filter(Boolean);
        if (parts.length >= 3)
            return { street: parts.slice(0, parts.length - 2).join(', '),
                ward: parts[parts.length - 2], city: parts[parts.length - 1] };
        return { street: addr || '', ward: null, city: parts.length === 2 ? parts[1] : null };
    }

    function fillAddrBlock(prefix, addrParts, filled) {
        setVal(prefix + 'STREET_NUMBERFld', addrParts.street, filled);
        if (addrParts.city) selectByText(prefix + 'CITY_IDFld', addrParts.city, filled);
        if (addrParts.ward) selectByText(prefix + 'WARD_IDFld', addrParts.ward, filled);
    }

    function fmtDob(iso) { // "yyyy-MM-dd" → "dd/mm/yyyy"
        if (!iso) return null;
        var p = iso.split('-');
        return p.length === 3 ? p[2] + '/' + p[1] + '/' + p[0] : iso;
    }

    // PERSON-BLOCK — prefix tùy vai trò ('C_OWN_PCtl_', 'C_REPCtl_', 'ctl00_C_MEM_PCtl_'…).
    function fillPerson(prefix, p, filled) {
        var P = prefix + 'PERSCtl_';
        checkId(P + 'PERSONChange', filled);
        setVal(P + 'FULL_NAMEFld', p.fullName, filled);
        setVal(P + 'PERS_DOC_NOFld', p.cccd, filled);
        setVal(P + 'DATE_OF_BIRTHFld', fmtDob(p.dateOfBirth), filled);
        if (p.gender === 'M' || p.gender === 'F')
            clickId(P + 'GENDER_IDFld_' + (p.gender === 'M' ? '0' : '1'), filled);
        else if (p.fullName) filled.miss.push(P + 'GENDER_IDFld_* (chưa khai giới tính)');
        setVal(P + 'PHONEFld', p.phone, filled);
        setVal(P + 'EMAILFld', p.email, filled);
        if (p.address || p.city || p.ward) {
            clickId(P + 'SET_AUTO_ADRESSFld_0', filled);
            var a = (p.city || p.ward)
                ? { street: p.address, ward: p.ward, city: p.city }
                : splitAddress(p.address);
            fillAddrBlock(P + 'ADDRCCtl_', a, filled);
        }
    }

    function clickStep(idx) {
        var l = document.getElementById('C_BLCtl_CtlList_LnkEdit_' + idx);
        if (l) l.click();
        return !!l;
    }

    // ── DN (dangkyquamang) — single-page wizard, flow như v2 ─────────────────
    function fillDnWizard(data) {
        var filled = { ok: [], miss: [] };
        var f = data.fields || {}, members = data.members || [];
        var wait = function (fn, ms) {
            return new Promise(function (r) { setTimeout(function () { fn(); r(); }, ms || 800); });
        };
        var seq = Promise.resolve();

        seq = seq.then(function () {
            clickStep(0);
        }).then(function () {
            return wait(function () {
                var sel = document.getElementById('C_REORGCtl_REORG_TYPE_IDFld');
                if (sel && sel.value !== 'N') {
                    sel.value = 'N';
                    sel.dispatchEvent(new Event('change', { bubbles: true }));
                    filled.ok.push('#C_REORGCtl_REORG_TYPE_IDFld=N');
                }
            });
        });

        seq = seq.then(function () {
            clickStep(1);
        }).then(function () {
            return wait(function () {
                var a = splitAddress(f.street);
                setVal('C_ADDRCtl_STREET_NUMBERFld', a.street, filled);
                if (a.city) selectByText('C_ADDRCtl_CITY_IDFld', a.city, filled);
            });
        }).then(function () {
            return wait(function () {
                var a = splitAddress(f.street);
                if (a.ward) selectByText('C_ADDRCtl_WARD_IDFld', a.ward, filled);
                setVal('C_DCONTClt_HO_PHONEFld', f.phone, filled);
                setVal('C_DCONTClt_HO_EMAILFld', f.email, filled);
            }, 1500);
        });

        (data.vsicCodes || []).forEach(function (code) {
            seq = seq.then(function () {
                clickStep(2);
            }).then(function () {
                return wait(function () {
                    if (setVal('C_newBusinessLineCode', code, filled)) {
                        var btn = document.getElementById('C_BtnAddBl');
                        if (btn) { btn.click(); filled.ok.push('vsic ' + code + ' +Thêm'); }
                        else filled.miss.push('#C_BtnAddBl');
                    }
                });
            });
        });

        if (f.nameVi) {
            seq = seq.then(function () {
                clickStep(4);
            }).then(function () {
                return wait(function () {
                    setVal('C_NAMEFld', f.nameVi, filled);
                    if (f.nameForeign) setVal('C_NAME_FFld', f.nameForeign, filled);
                    if (f.nameShort) setVal('C_SHORT_NAMEFld', f.nameShort, filled);
                });
            });
        }

        if (f.charterVnd) {
            seq = seq.then(function () {
                clickStep(5);
            }).then(function () {
                return wait(function () {
                    setVal('C_UC_DW_CAPITALEditCtl_CPT_CHARTER_AMOUNTFld', f.charterVnd, filled);
                    var srcAmt = findInput(['CtlSourceList', '_1_', 'AMOUNT']);
                    if (srcAmt) { srcAmt.value = f.charterVnd; srcAmt.dispatchEvent(new Event('change', { bubbles: true })); filled.ok.push('src tư nhân=' + f.charterVnd); }
                    var srcPct = findInput(['CtlSourceList', '_1_', 'RATIO_PERCENT']);
                    if (srcPct) { srcPct.value = '100'; srcPct.dispatchEvent(new Event('change', { bubbles: true })); filled.ok.push('src tư nhân=100%'); }
                    var asAmt = findInput(['CtlList_ASSET', '_0_', 'AMOUNT']);
                    if (asAmt) { asAmt.value = f.charterVnd; asAmt.dispatchEvent(new Event('change', { bubbles: true })); filled.ok.push('asset VND=' + f.charterVnd); }
                    var asPct = findInput(['CtlList_ASSET', '_0_', 'RATIO']);
                    if (asPct) { asPct.value = '100'; asPct.dispatchEvent(new Event('change', { bubbles: true })); filled.ok.push('asset VND=100%'); }
                });
            });
        }

        var rep = data.legalRep || members[0];
        var owner = members.find(function (m) { return m.isBeneficialOwner; }) || rep;
        if (owner) {
            seq = seq.then(function () {
                clickStep(3);
            }).then(function () {
                return wait(function () {
                    clickId('C_OwnerSelectRadioTypeFld_1', filled);
                    fillPerson('C_OWN_PCtl_', owner, filled);
                }, 1500);
            });
        }
        if (rep) {
            seq = seq.then(function () {
                clickStep(7);
            }).then(function () {
                return wait(function () {
                    var repForm = document.getElementById('C_REPCtl_PERSCtl_FULL_NAMEFld');
                    if (!repForm) clickId('C_btnNew', filled);
                });
            }).then(function () {
                return wait(function () {
                    selectByText('C_REPCtl_REPR_POSITION_IDFld', 'Giám đốc', filled);
                    fillPerson('C_REPCtl_', rep, filled);
                }, 1500);
            });
            seq = seq.then(function () {
                clickStep(11);
            }).then(function () {
                return wait(function () {
                    clickId('C_IS_REPRESENTATIVE_BUTTON', filled);
                    fillPerson('C_PERSCtl_', rep, filled);
                    var postal = document.getElementById('C_POSTAL_SERVICEFld');
                    if (postal && !postal.value && f.street) {
                        postal.value = f.street;
                        filled.ok.push('#C_POSTAL_SERVICEFld');
                    }
                }, 1500);
            });
        }

        seq = seq.then(function () {
            clickStep(11);
        }).then(function () {
            return wait(function () {
                setVal('buyerName', (rep && rep.fullName) || f.nameVi, filled);
                setVal('buyerEmail', f.email, filled);
                setVal('buyerPhone', f.phone, filled);
                setVal('buyerAddress', f.street, filled);
            });
        });
        return seq.then(function () { return filled; });
    }

    // ── HTX/HKD (htx.dkkd / hokinhdoanh.dkkd) — mỗi khối là 1 trang .aspx ─────
    // Nhận dạng form hiện tại bằng field đặc trưng → fill đúng phần đó.
    var C = 'ctl00_C_';

    function fillHtxEntryPage(data, filled) {
        // Registration.aspx — chọn loại đăng ký + loại hình (2 trang wizard đầu).
        if (document.getElementById(C + 'myWizard_CtlType_0')) {
            checkId(C + 'myWizard_CtlType_0', filled); // NEW = Thành lập mới
            return 'entry-type (bấm Tiếp theo)';
        }
        if (document.getElementById(C + 'myWizard_CtlEntType_0')) {
            checkId(C + 'myWizard_CtlEntType_0', filled); // CO = Hợp tác xã
            return 'entry-legal-form (bấm Tiếp theo)';
        }
        if (document.getElementById(C + 'myWizard_FinishNavigationTemplateContainerID_FinishButton')) {
            return 'entry-confirm (bấm Bắt đầu)';
        }
        return null;
    }

    function fillHtxCurrentPage(data, filled) {
        var f = data.fields || {}, members = data.members || [];

        var entry = fillHtxEntryPage(data, filled);
        if (entry) return entry;

        if (document.getElementById(C + 'REORGCtl_REORG_TYPE_IDFld')) {
            var sel = document.getElementById(C + 'REORGCtl_REORG_TYPE_IDFld');
            if (sel.value !== 'N') { sel.value = 'N'; sel.dispatchEvent(new Event('change', { bubbles: true })); }
            filled.ok.push('reorg=N');
            return 'hình-thức';
        }

        if (document.getElementById(C + 'DROP_NAME_TYPE') || document.getElementById(C + 'NAMEFld')) {
            setVal(C + 'NAMEFld', f.nameVi, filled);
            setVal(C + 'NAME_FFld', f.nameForeign, filled);
            setVal(C + 'SHORT_NAMEFld', f.nameShort, filled);
            filled.miss.push('nhớ bấm Kiểm tra trùng tên trước khi Lưu');
            return 'ten';
        }

        if (document.getElementById(C + 'ADDRCtl_STREET_NUMBERFld') && document.getElementById(C + 'DCONTClt_HO_PHONEFld')) {
            var a = (f.city || f.ward) ? { street: f.street, ward: f.ward, city: f.city } : splitAddress(f.street);
            fillAddrBlock(C + 'ADDRCtl_', a, filled);
            setVal(C + 'DCONTClt_HO_PHONEFld', f.phone, filled);
            setVal(C + 'DCONTClt_HO_EMAILFld', f.email, filled);
            filled.miss.push('ward cascade theo city — nếu ward chưa vào, đợi postback rồi chọn tay');
            return 'dia-chi';
        }

        if (document.getElementById(C + 'newBusinessLineCode')) {
            var codes = data.vsicCodes || [];
            var ptr = parseInt(sessionStorage.getItem('vananFillVsicIdx') || '0', 10);
            if (ptr < codes.length) {
                sessionStorage.setItem('vananFillVsicIdx', String(ptr + 1)); // trước click — postback wipe context
                if (setVal(C + 'newBusinessLineCode', codes[ptr], filled)) {
                    var addBtn = document.getElementById(C + 'BtnAddBl');
                    if (addBtn) { addBtn.click(); filled.ok.push('vsic ' + codes[ptr] + ' +Thêm'); }
                    else filled.miss.push('bấm "Thêm ngành nghề bằng mã số"');
                }
                if (ptr + 1 < codes.length)
                    filled.miss.push('sau postback chạy lại bookmarklet cho mã tiếp (' + (ptr + 1) + '/' + codes.length + ')');
            } else {
                filled.ok.push('vsic xong ' + codes.length + ' mã');
            }
            if (document.getElementById(C + 'BUSINESS_ACT_TEXTFld'))
                setVal(C + 'BUSINESS_ACT_TEXTFld', f.businessActivityText, filled);
            return 'nganh-nghe';
        }

        // Vốn: htx = UC_DW_CAPITALEditCtl_ prefix + bảng nguồn; hkd = bare C_CPT_CHARTER_AMOUNTFld.
        if (document.getElementById(C + 'CPT_CHARTER_AMOUNTFld') && !document.getElementById(C + 'UC_DW_CAPITALEditCtl_CPT_CHARTER_AMOUNTFld')) {
            setVal(C + 'CPT_CHARTER_AMOUNTFld', f.charterVnd, filled);
            return 'von';
        }
        if (document.getElementById(C + 'UC_DW_CAPITALEditCtl_CPT_CHARTER_AMOUNTFld')) {
            setVal(C + 'UC_DW_CAPITALEditCtl_CPT_CHARTER_AMOUNTFld', f.charterVnd, filled);
            var srcAmt = findInput(['CtlSourceList', 'ctl02', 'AMOUNT']);
            if (srcAmt && f.charterVnd) { srcAmt.value = f.charterVnd; srcAmt.dispatchEvent(new Event('change', { bubbles: true })); filled.ok.push('src=' + f.charterVnd); }
            var srcPct = findInput(['CtlSourceList', 'ctl02', 'RATIO_PERCENT']);
            if (srcPct) { srcPct.value = '100'; srcPct.dispatchEvent(new Event('change', { bubbles: true })); filled.ok.push('src=100%'); }
            return 'von';
        }

        // Member listing → auto mở form Tạo mới cho thành viên kế.
        if (/DW_MEMBER_VWListing/.test(location.pathname)) {
            var mi = parseInt(sessionStorage.getItem(MEMBER_PTR_KEY) || '0', 10);
            if (mi < members.length) {
                var bn = document.getElementById(C + 'btnNew');
                if (bn) { bn.click(); filled.ok.push('mở form thành viên #' + (mi + 1) + '/' + members.length); }
            } else filled.ok.push('members xong ' + members.length);
            return 'member-listing';
        }

        // Member edit form (InformationOfMembers).
        if (document.getElementById(C + 'MEM_PCtl_PERSCtl_FULL_NAMEFld')) {
            var idx = parseInt(sessionStorage.getItem(MEMBER_PTR_KEY) || '0', 10);
            var m = members[Math.min(idx, members.length - 1)];
            if (m) {
                checkId(C + 'CtlType_0', filled); // Cá nhân
                clickId(C + 'MEM_PCtl_PARTNER_TYPE_IDFld_0', filled); // chính thức
                fillPerson(C + 'MEM_PCtl_', m, filled);
                setVal(C + 'MEM_PCtl_CPT_CONTR_AMOUNTFld', m.capitalShare, filled);
                setVal(C + 'MEM_PCtl_CPT_OWNERSHP_PERCENTFld', m.sharePercent, filled);
            }
            if (idx < members.length - 1) {
                sessionStorage.setItem(MEMBER_PTR_KEY, String(idx + 1));
                filled.miss.push('Lưu xong chạy lại bookmarklet cho thành viên #' + (idx + 2) + '/' + members.length);
            }
            return 'member-form (' + (idx + 1) + '/' + members.length + ')';
        }

        // Chủ hộ HKD (Information_of_owner.aspx) — OWN_PCtl_ + OWNER_TYPE radio.
        if (document.getElementById(C + 'OWN_PCtl_PERSCtl_FULL_NAMEFld')) {
            checkId(C + 'OWNER_TYPE_RbBox_0', filled); // P = Cá nhân
            var ownr = members.find(function (m) { return m.isBeneficialOwner; })
                || data.legalRep || members[0];
            if (ownr) fillPerson(C + 'OWN_PCtl_', ownr, filled);
            filled.miss.push('>1 thành viên hộ gia đình → chọn radio "Các thành viên hộ gia đình" + nhập tay');
            return 'chu-ho';
        }

        // Giám đốc / ĐDPL edit forms (REPCtl_).
        if (document.getElementById(C + 'REPCtl_PERSCtl_FULL_NAMEFld')) {
            var rep = data.legalRep || members[0];
            var isDirector = /Legal_Director/.test(location.pathname);
            if (rep) {
                selectByText(C + 'REPCtl_REPR_POSITION_IDFld', isDirector ? 'Giám đốc' : (rep.position || 'Chủ tịch'), filled);
                fillPerson(C + 'REPCtl_', rep, filled);
            }
            return isDirector ? 'giam-doc' : 'dai-dien-phap-luat';
        }

        if (document.getElementById(C + 'UC_DW_TAXEditCtl_REP_RECV_ADDR_TYPEFld_0')
            || document.getElementById(C + 'UC_DW_TAXEditCtl_TAX_ACCOUNTING_IDFld')) {
            checkId(C + 'UC_DW_TAXEditCtl_REP_RECV_ADDR_TYPEFld_0', filled); // giống trụ sở
            if (document.getElementById(C + 'UC_DW_TAXEditCtl_TAX_CAL_METHOD_IDRbBox_0'))
                checkId(C + 'UC_DW_TAXEditCtl_TAX_CAL_METHOD_IDRbBox_0', filled); // DEC = kê khai
            setVal(C + 'UC_DW_TAXEditCtl_REP_RECEIVER_PHONEFld', f.phone, filled);
            setVal(C + 'UC_DW_TAXEditCtl_REP_RECEIVER_EMAILFld', f.email, filled);
            var rep2 = data.legalRep || members[0];
            if (rep2) {
                setVal(C + 'UC_DW_TAXEditCtl_DIRECTOR_FULL_NAMEFld', rep2.fullName, filled);
                setVal(C + 'UC_DW_TAXEditCtl_DIRECTOR_PERS_DOC_NOFld', rep2.cccd, filled);
                setVal(C + 'UC_DW_TAXEditCtl_DIRECTOR_PHONEFld', rep2.phone, filled);
            }
            setVal(C + 'UC_DW_TAXEditCtl_TOTAL_OF_LABORSFld', f.totalLabors, filled);
            filled.miss.push('VAT method + kế toán trưởng: chọn tay nếu có');
            return 'thue';
        }

        if (document.getElementById(C + 'PERSCtl_FULL_NAMEFld') && document.getElementById(C + 'IS_REPRESENTATIVE_BUTTON')) {
            var rep3 = data.legalRep || members[0];
            checkId(C + 'IS_REPRESENTATIVE_BUTTON', filled);
            if (rep3) fillPerson(C, rep3, filled);
            var postal = document.getElementById(C + 'POSTAL_SERVICEFld');
            if (postal && !postal.value && f.street) { postal.value = f.street; filled.ok.push('postal'); }
            return 'nguoi-nop';
        }

        // Trang văn bản/ký số (DW_DOCUMENTEdit) — attach + ký làm tay.
        if (/DW_DOCUMENTEdit/.test(location.pathname) || document.getElementById(C + 'btnAccept')) {
            filled.miss.push('Trang ký/nộp: in Giấy đề nghị, đính kèm văn bản, ký số — làm tay, script không đụng');
            return 'van-ban-ky';
        }

        return null;
    }

    function showReport(filled, data, where) {
        var box = document.createElement('div');
        box.style.cssText = 'position:fixed;top:10px;right:10px;z-index:999999;background:#fff;' +
            'border:2px solid #2e7d32;padding:12px;max-width:440px;max-height:70vh;overflow:auto;' +
            'font:12px/1.4 monospace;box-shadow:0 4px 16px rgba(0,0,0,.3)';
        var warn = (data.warnings || []).map(function (w) {
            return '<span style="color:#e65100">⚠ ' + w + '</span>';
        }).join('<br>');
        var docs = (data.docs || []).map(function (d) {
            return '<span>📎 ' + d.kind + ' — ' + d.fileName + ' (attach tay ở Văn bản đính kèm)</span>';
        }).join('<br>');
        var extraMembers = (data.members || []).filter(function (m) {
            return !m.isLegalRepresentative && !m.isBeneficialOwner;
        });
        var memNote = extraMembers.length && data.portalForm === 'dn'
            ? '<br><br><b>Thành viên điền tay (' + extraMembers.length + '):</b><br>' +
              extraMembers.map(function (m) { return '• ' + m.fullName; }).join('<br>')
            : '';
        var multiPageNote = data.portalForm === 'htx' || data.portalForm === 'hkd'
            ? '<br><span style="color:#555">ℹ Wizard nhiều trang — chạy lại bookmarklet trên MỖI trang để fill tiếp (thứ tự khối theo sidebar).</span>'
            : '';
        box.innerHTML = '<b>VanAn Portal Fill v' + VERSION + '</b> [' + data.portalForm + ']' +
            (where ? ' → <b>' + where + '</b>' : '') + ' — ' + filled.ok.length +
            ' ô đã điền' + (filled.miss.length ? ', <b style="color:#c62828">' + filled.miss.length +
            ' cần điền tay</b>' : '') + multiPageNote +
            '<br><span style="color:#555">⚠ Verify lại radio Giới tính + bấm Kiểm tra trùng tên trước khi Lưu.</span>' +
            (warn ? '<br><br>' + warn : '') +
            (docs ? '<br><br>' + docs : '') + memNote +
            '<br><span style="color:#c62828">' + filled.miss.join('<br>') + '</span>' +
            '<br><button id="vananFillClose" style="margin-top:6px">Đóng</button>' +
            (data.portalForm === 'htx' || data.portalForm === 'hkd'
                ? ' <button id="vananFillNew" style="margin-top:6px">Nạp JSON mới</button>' : '');
        document.body.appendChild(box);
        document.getElementById('vananFillClose').onclick = function () { box.remove(); };
        var newBtn = document.getElementById('vananFillNew');
        if (newBtn) newBtn.onclick = function () {
            try { sessionStorage.removeItem(STORE_KEY); sessionStorage.removeItem(MEMBER_PTR_KEY); sessionStorage.removeItem('vananFillVsicIdx'); } catch (e) { }
            box.remove();
            pickFile();
        };
    }

    function pickFile() {
        var inp = document.createElement('input');
        inp.type = 'file'; inp.accept = '.json,application/json';
        inp.onchange = function () {
            var f = inp.files[0];
            if (!f) return;
            var r = new FileReader();
            r.onload = function () { run(r.result); };
            r.readAsText(f);
        };
        inp.click();
    }

    function run(json) {
        var data;
        try { data = JSON.parse(json); }
        catch (e) { alert('File không phải JSON portal-export hợp lệ.'); return; }
        if (!data.portalForm) { alert('JSON thiếu portalForm — đúng file portal-export?'); return; }

        // Payload persist qua sessionStorage — form nào cũng fill được khi điều hướng.
        try { sessionStorage.setItem(STORE_KEY, json); } catch (e) { /* private mode */ }

        if (data.portalForm === 'dn') {
            fillDnWizard(data).then(function (filled) { showReport(filled, data); });
            return;
        }
        if (data.portalForm === 'htx' || data.portalForm === 'hkd') {
            var filled = { ok: [], miss: [] };
            var where = fillHtxCurrentPage(data, filled);
            if (!where) {
                alert('Không nhận dạng được form trên trang này. Mở wizard ĐK hồ sơ rồi chạy lại bookmarklet trên từng khối.');
                return;
            }
            showReport(filled, data, where);
            return;
        }
        alert('portalForm "' + data.portalForm + '" chưa được hỗ trợ.');
    }

    // Nếu đã có payload trong sessionStorage và user chỉ bấm bookmarklet → fill luôn,
    // không hỏi file nữa (multi-page flow).
    var cached = null;
    try { cached = sessionStorage.getItem(STORE_KEY); } catch (e) { /* ignore */ }

    if (cached) {
        var cachedData;
        try { cachedData = JSON.parse(cached); } catch (e) { cachedData = null; }
        if (cachedData && (cachedData.portalForm === 'htx' || cachedData.portalForm === 'hkd')) {
            var filled0 = { ok: [], miss: [] };
            var where0 = fillHtxCurrentPage(cachedData, filled0);
            if (where0) { showReport(filled0, cachedData, where0); return; }
        }
    }

    pickFile();
})();
