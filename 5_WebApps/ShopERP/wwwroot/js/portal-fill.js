// BR-9 Phase 2: VanAn Portal Filler — autofill form dangkyquamang.dkkd.gov.vn từ JSON portal-export.
// Chạy trong session user đã đăng nhập. Không lưu credential, không gửi dữ liệu đi đâu.
// Input contract: PortalExportDto (portalForm, fields{nameVi,street,charterVnd,phone,email},
// vsicCodes, legalRep, members[], docs[], warnings[]).
// Selector map: docs/portal-maps/dn.json (surveyed 2026-12-10 trên session VNeID thật).
// v2: đúng surveyed selectors + person block đầy đủ (dob/gender/địa chỉ/liên hệ) + steps 0/5/8/11.
(function () {
    'use strict';
    var VERSION = '2';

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
        // prefix ví dụ 'C_ADDRCtl_' hoặc 'C_OWN_PCtl_PERSCtl_ADDRCCtl_'
        setVal(prefix + 'STREET_NUMBERFld', addrParts.street, filled);
        if (addrParts.city) selectByText(prefix + 'CITY_IDFld', addrParts.city, filled);
        if (addrParts.ward) selectByText(prefix + 'WARD_IDFld', addrParts.ward, filled);
    }

    function fmtDob(iso) { // "yyyy-MM-dd" → "dd/mm/yyyy"
        if (!iso) return null;
        var p = iso.split('-');
        return p.length === 3 ? p[2] + '/' + p[1] + '/' + p[0] : iso;
    }

    // PERSON-BLOCK (dn.json §PERSON-BLOCK) — prefix tùy vai trò.
    function fillPerson(prefix, p, filled) {
        var P = prefix + 'PERSCtl_';
        setVal(P + 'FULL_NAMEFld', p.fullName, filled);
        setVal(P + 'PERS_DOC_NOFld', p.cccd, filled);
        setVal(P + 'DATE_OF_BIRTHFld', fmtDob(p.dateOfBirth), filled);
        if (p.gender === 'M' || p.gender === 'F')
            clickId(P + 'GENDER_IDFld_' + (p.gender === 'M' ? '0' : '1'), filled);
        else if (p.fullName) filled.miss.push(P + 'GENDER_IDFld_* (chưa khai giới tính)');
        setVal(P + 'PHONEFld', p.phone, filled);
        setVal(P + 'EMAILFld', p.email, filled);
        // Địa chỉ: "Khác thường trú" → điền ADDR-BLOCK.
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

    function fillDnWizard(data) {
        var filled = { ok: [], miss: [] };
        var f = data.fields || {}, members = data.members || [];
        var wait = function (fn, ms) {
            return new Promise(function (r) { setTimeout(function () { fn(); r(); }, ms || 800); });
        };
        var seq = Promise.resolve();

        // Bước 0 — Hình thức đăng ký: Thành lập mới (N).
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

        // Bước 1 — Địa chỉ + liên hệ.
        seq = seq.then(function () {
            clickStep(1);
        }).then(function () {
            return wait(function () {
                var a = splitAddress(f.street);
                setVal('C_ADDRCtl_STREET_NUMBERFld', a.street, filled);
                if (a.city) selectByText('C_ADDRCtl_CITY_IDFld', a.city, filled);
            });
        }).then(function () {
            return wait(function () { // ward cascade theo city — đợi postback
                var a = splitAddress(f.street);
                if (a.ward) selectByText('C_ADDRCtl_WARD_IDFld', a.ward, filled);
                setVal('C_DCONTClt_HO_PHONEFld', f.phone, filled);
                setVal('C_DCONTClt_HO_EMAILFld', f.email, filled);
            }, 1500);
        });

        // Bước 2 — Ngành nghề VSIC: gõ mã + bấm Thêm.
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

        // Bước 4 — Tên doanh nghiệp.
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

        // Bước 5 — Vốn điều lệ + nguồn vốn tư nhân 100% + tài sản VND (best-effort).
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

        // Person blocks: CSH (3) + ĐDPL (7) + người nộp (11).
        var rep = data.legalRep || members[0];
        var owner = members.find(function (m) { return m.isBeneficialOwner; }) || rep;
        if (owner) {
            seq = seq.then(function () {
                clickStep(3);
            }).then(function () {
                return wait(function () {
                    clickId('C_OwnerSelectRadioTypeFld_1', filled); // Cá nhân
                    fillPerson('C_OWN_PCtl_', owner, filled);
                }, 1500);
            });
        }
        if (rep) {
            seq = seq.then(function () {
                clickStep(7);
            }).then(function () {
                return wait(function () {
                    // ĐDPL list: Tạo mới nếu chưa có dòng form mở.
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
                    clickId('C_IS_REPRESENTATIVE_BUTTON', filled); // đại diện nộp
                    fillPerson('C_PERSCtl_', rep, filled);
                    var postal = document.getElementById('C_POSTAL_SERVICEFld');
                    if (postal && !postal.value && f.street) {
                        postal.value = f.street;
                        filled.ok.push('#C_POSTAL_SERVICEFld');
                    }
                }, 1500);
            });
        }

        // Biên lai điện tử (cùng khối 11).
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

    function showReport(filled, data) {
        var box = document.createElement('div');
        box.style.cssText = 'position:fixed;top:10px;right:10px;z-index:999999;background:#fff;' +
            'border:2px solid #2e7d32;padding:12px;max-width:440px;max-height:70vh;overflow:auto;' +
            'font:12px/1.4 monospace;box-shadow:0 4px 16px rgba(0,0,0,.3)';
        var warn = (data.warnings || []).map(function (w) {
            return '<span style="color:#e65100">⚠ ' + w + '</span>';
        }).join('<br>');
        var docs = (data.docs || []).map(function (d) {
            return '<span>📎 ' + d.kind + ' — ' + d.fileName + ' (attach tay ở bước Văn bản đính kèm)</span>';
        }).join('<br>');
        var extraMembers = (data.members || []).filter(function (m) {
            return !m.isLegalRepresentative && !m.isBeneficialOwner;
        });
        var memNote = extraMembers.length
            ? '<br><br><b>Thành viên điền tay (' + extraMembers.length + '):</b><br>' +
              extraMembers.map(function (m) { return '• ' + m.fullName; }).join('<br>')
            : '';
        box.innerHTML = '<b>VanAn Portal Fill v' + VERSION + '</b> — ' + filled.ok.length +
            ' ô đã điền' + (filled.miss.length ? ', <b style="color:#c62828">' + filled.miss.length +
            ' cần điền tay</b>' : '') +
            '<br><span style="color:#555">⚠ Form cổng: verify lại radio Giới tính (map ghi chú label Nam/Nữ có thể ngược) + nhớ bấm Kiểm tra trùng tên trước khi lưu.</span>' +
            (warn ? '<br><br>' + warn : '') +
            (docs ? '<br><br>' + docs : '') + memNote +
            '<br><span style="color:#c62828">' + filled.miss.join('<br>') + '</span>' +
            '<br><button id="vananFillClose" style="margin-top:6px">Đóng</button>';
        document.body.appendChild(box);
        document.getElementById('vananFillClose').onclick = function () { box.remove(); };
    }

    function run(json) {
        var data;
        try { data = JSON.parse(json); }
        catch (e) { alert('File không phải JSON portal-export hợp lệ.'); return; }
        if (!data.portalForm) { alert('JSON thiếu portalForm — đúng file portal-export?'); return; }
        if (data.portalForm !== 'dn') {
            alert('portalForm "' + data.portalForm + '" — HKD/HTX deferred (Phase 2 chỉ map DN).');
            return;
        }
        fillDnWizard(data).then(function (filled) { showReport(filled, data); });
    }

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
})();
