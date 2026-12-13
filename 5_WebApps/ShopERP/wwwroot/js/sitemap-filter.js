// NAV-UX Đợt 1 P1 (2026-12-13): sitemap client-side filter — lọc .sitemap-link
// theo text (case-insensitive + bỏ dấu tiếng Việt), ẩn card rỗng, hiện "không tìm thấy".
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
    page.querySelectorAll('.sitemap-link').forEach(function (link) {
        var match = q === '' || norm(link.textContent).indexOf(q) !== -1;
        link.style.display = match ? '' : 'none';
        if (match) anyVisible = true;
    });
    page.querySelectorAll('.vanan-card').forEach(function (card) {
        var links = card.querySelectorAll('.sitemap-link');
        if (links.length === 0) return;
        var visible = Array.prototype.some.call(links, function (l) { return l.style.display !== 'none'; });
        card.style.display = visible ? '' : 'none';
    });
    var empty = page.querySelector('[data-testid="sitemap-no-results"]');
    if (empty) empty.hidden = !(q !== '' && !anyVisible);
};
