// NAV-UX Đợt 1 P1 (2026-12-13): sitemap client-side filter — CHỈ search trên
// link đang hiển thị cho user hiện tại. Link bị ẩn vì lý do khác (CSS, hidden
// attr, card ẩn ngoài filter) bị bỏ qua — không bao giờ match hay bị un-hide.
// Link/card bị filter ẩn được đánh dấu data-sf-hidden để phân biệt với ẩn gốc
// (cho phép re-eval + restore khi query đổi/xóa).
// DOM manipulation thuần (display:none) — không re-render Blazor.
window.vanAn = window.vanAn || {};
window.vanAn.filterSitemap = function (query) {
    var page = document.querySelector('[data-testid="sitemap-page"]');
    if (!page) return;
    var norm = function (s) {
        return (s || '').toLowerCase()
            .normalize('NFD').replace(/[\u0300-\u036f]/g, '')
            .replace(/[đĐ]/g, 'd');
    };
    var q = norm(query).trim();
    var anyVisible = false;

    // offsetParent === null khi element (hoặc ancestor) display:none / hidden attr.
    var isShown = function (el) {
        return el.offsetParent !== null && !el.hidden;
    };

    page.querySelectorAll('.sitemap-link').forEach(function (link) {
        var hiddenByFilter = link.getAttribute('data-sf-hidden') === '1';
        var eligible = hiddenByFilter || isShown(link);
        var match = eligible && (q === '' || norm(link.textContent).indexOf(q) !== -1);
        if (match) {
            link.style.display = '';
            link.removeAttribute('data-sf-hidden');
            anyVisible = true;
        } else if (eligible) {
            link.style.display = 'none';
            link.setAttribute('data-sf-hidden', '1');
        }
        // !eligible: link đang ẩn vì lý do ngoài filter — giữ nguyên, không match.
    });

    page.querySelectorAll('.vanan-card').forEach(function (card) {
        var links = card.querySelectorAll('.sitemap-link');
        if (links.length === 0) return;
        var cardHiddenByFilter = card.getAttribute('data-sf-hidden') === '1';
        var cardEligible = cardHiddenByFilter || isShown(card);
        var anyLinkShown = Array.prototype.some.call(links, function (l) {
            return l.style.display !== 'none';
        });
        if (anyLinkShown) {
            if (cardEligible) {
                card.style.display = '';
                card.removeAttribute('data-sf-hidden');
            }
        } else if (cardEligible) {
            card.style.display = 'none';
            card.setAttribute('data-sf-hidden', '1');
        }
        // Card ẩn vì lý do ngoài filter → không đụng.
    });

    var empty = page.querySelector('[data-testid="sitemap-no-results"]');
    if (empty) empty.hidden = !(q !== '' && !anyVisible);
};
