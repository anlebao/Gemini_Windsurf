// BR-9: VanAn Portal Filler — autofill form dangkyquamang.dkkd.gov.vn từ JSON portal-export.
// Chạy trong session user đã đăng nhập. Không lưu credential, không gửi dữ liệu đi đâu.
// Input contract: PortalExportDto (portalForm, fields{nameVi,street,charterVnd,phone,email},
// vsicCodes, legalRep, members[], docs[], warnings[]). Map: docs/portal-maps/dn.json.
(function () {
    'use strict';
    var VERSION = '1';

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

    function selectByText(id, text, filled) {
        if (!text) return false;
        var el = document.getElementById(id);
        if (!el) { filled.miss.push('#' + id); return false; }
        var want = strip(text), hit = null, multi = 0;
        for (var i = 0; i < el.options.length; i++) {
            var t = strip(el.options[i].text);
            if (t === want || (want && (t.indexOf(want) >= 0 || want.indexOf(t) >= 0))) { hit = el.options[i]; multi++; }
        }
        if (!hit) { filled.miss.push('#' + id + ' (không có opsi ~ "' + text + '")'); return false; }
        if (multi > 1) { filled.miss.push('#' + id + ' (' + multi + ' opsi ~ "' + text + '" — chọn tay)'); return false; }
        el.value = hit.value;
        el.dispatchEvent(new Event('change', { bubbles: true }));
        el.style.boxShadow = '0 0 0 2px #2e7d32';
        filled.ok.push('#' + id + '=' + hit.text);
        return true;
    }

    // Person block: prefix tùy vai trò (C_OWN_PCtl_ CSH / C_REPCtl_ ĐDPL / C_PERSCtl_ người nộp).
    // CaseMember hanya punya fullName/cccd/address — field lain (dob, gender) dibiarkan untuk isi manual.
    function fillPerson(prefix, p, filled) {
        setVal(prefix + 'PERSCtl_NAMEFld', p.fullName, filled);
        setVal(prefix + 'PERSCtl_ID_NUMBERFld', p.cccd, filled);
        setVal(prefix + 'PERSCtl_ADDRCCtl_STREETFld', p.address, filled);
        setVal(prefix + 'PERSCtl_ADDRDCtl_STREETFld', p.address, filled);
    }

    function clickStep(idx) {
        var l = document.getElementById('C_BLCtl_CtlList_LnkEdit_' + idx);
        if (l) l.click();
        return !!l;
    }

    function fillDnWizard(data) {
        var filled = { ok: [], miss: [] };
        var f = data.fields || {}, members = data.members || [];
        var wait = function (fn) { return new Promise(function (r) { setTimeout(function () { fn(); r(); }, 700); }); };
        var seq = Promise.resolve();

        // Bước 1 — Địa chỉ + kontak: street text; city/ward fuzzy-match dari potongan koma terakhir.
        seq = seq.then(function () {
            clickStep(1);
        }).then(function () {
            return wait(function () {
                if (f.street) {
                    var parts = f.street.split(',').map(function (s) { return s.trim(); });
                    setVal('C_ADDRCtl_STREETFld', f.street, filled);
                    if (parts.length >= 2) {
                        selectByText('C_ADDRCtl_WARDFld', parts[parts.length - 2], filled);
                        selectByText('C_ADDRCtl_CITYFld', parts[parts.length - 1], filled);
                    }
                }
                setVal('C_DCONTClt_HO_PHONEFld', f.phone, filled);
                setVal('C_DCONTClt_HO_EMAILFld', f.email, filled);
            });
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
                return wait(function () { setVal('C_NAMEFld', f.nameVi, filled); });
            });
        }
        // Bước 5 — Vốn.
        if (f.charterVnd) {
            seq = seq.then(function () {
                clickStep(5);
            }).then(function () {
                return wait(function () {
                    setVal('C_UC_DW_CAPITALEditCtl_CPT_CHARTER_AMOUNTFld', f.charterVnd, filled);
                });
            });
        }
        // Bước 3 CSH + 7 ĐDPL + 11 người nộp — pakai legalRep (fallback member pertama).
        var owner = data.legalRep || members[0];
        if (owner) {
            [3, 7, 11].forEach(function (stepIdx, i) {
                var prefix = ['C_OWN_PCtl_', 'C_REPCtl_', 'C_PERSCtl_'][i];
                seq = seq.then(function () {
                    clickStep(stepIdx);
                }).then(function () {
                    return wait(function () { fillPerson(prefix, owner, filled); });
                });
            });
        }
        // Bước 11 lanjutan — biên lai điện tử.
        seq = seq.then(function () {
            clickStep(11);
        }).then(function () {
            return wait(function () {
                setVal('buyerName', (owner && owner.fullName) || f.nameVi, filled);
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
            'border:2px solid #2e7d32;padding:12px;max-width:420px;max-height:70vh;overflow:auto;' +
            'font:12px/1.4 monospace;box-shadow:0 4px 16px rgba(0,0,0,.3)';
        var warn = (data.warnings || []).map(function (w) {
            return '<span style="color:#e65100">⚠ ' + w + '</span>';
        }).join('<br>');
        var docs = (data.docs || []).map(function (d) {
            return '<span>📎 ' + d.kind + ' — ' + d.fileName + ' (attach manual di langkah Văn bản đính kèm)</span>';
        }).join('<br>');
        box.innerHTML = '<b>VanAn Portal Fill v' + VERSION + '</b> — ' + filled.ok.length +
            ' ô terisi' + (filled.miss.length ? ', <b style="color:#c62828">' + filled.miss.length +
            ' perlu isi manual</b>' : '') +
            (warn ? '<br><br>' + warn : '') +
            (docs ? '<br><br>' + docs : '') +
            '<br><span style="color:#c62828">' + filled.miss.join('<br>') + '</span>' +
            '<br><button id="vananFillClose" style="margin-top:6px">Tutup</button>';
        document.body.appendChild(box);
        document.getElementById('vananFillClose').onclick = function () { box.remove(); };
    }

    function run(json) {
        var data;
        try { data = JSON.parse(json); }
        catch (e) { alert('File bukan JSON portal-export yang valid.'); return; }
        if (!data.portalForm) { alert('JSON tanpa portalForm — file portal-export yang benar?'); return; }
        if (data.portalForm !== 'dn') {
            alert('portalForm "' + data.portalForm + '" belum ada map (Phase 2 — hkd/htx).');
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
