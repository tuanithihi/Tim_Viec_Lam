// ── Public Search, Autocomplete, Geo Cascade & Detail Actions ────────────────

(function () {
    'use strict';

    // 1. Autocomplete từ khóa từ /api/jobs/suggest
    function initKeywordSuggest(inputId, listId, formId) {
        var input = document.getElementById(inputId);
        var list = document.getElementById(listId);
        if (!input || !list) return;

        var timer = null;
        var typeLabels = { job: 'Việc làm', skill: 'Kỹ năng', company: 'Công ty' };

        function hideList() {
            list.innerHTML = '';
            list.classList.add('d-none');
        }

        function renderSuggestions(items) {
            list.innerHTML = '';
            if (!items || items.length === 0) {
                hideList();
                return;
            }

            items.forEach(function (item) {
                var li = document.createElement('li');
                li.className = 'suggest-item';
                li.setAttribute('role', 'option');

                var textSpan = document.createElement('span');
                textSpan.textContent = item.text || '';

                var badge = document.createElement('span');
                badge.className = 'suggest-type-badge';
                badge.textContent = typeLabels[item.type] || 'Gợi ý';

                li.appendChild(textSpan);
                li.appendChild(badge);

                li.addEventListener('mousedown', function (e) {
                    e.preventDefault();
                    input.value = item.text || '';
                    hideList();
                    if (formId) {
                        var form = document.getElementById(formId);
                        if (form) form.submit();
                    }
                });

                list.appendChild(li);
            });

            list.classList.remove('d-none');
        }

        input.addEventListener('input', function () {
            var q = input.value.trim();
            clearTimeout(timer);
            if (q.length < 1) {
                hideList();
                return;
            }

            timer = setTimeout(function () {
                fetch('/api/jobs/suggest?q=' + encodeURIComponent(q))
                    .then(function (res) { return res.ok ? res.json() : null; })
                    .then(function (data) {
                        if (data && Array.isArray(data.suggestions)) {
                            renderSuggestions(data.suggestions);
                        } else {
                            hideList();
                        }
                    })
                    .catch(function () { hideList(); });
            }, 220);
        });

        input.addEventListener('blur', function () {
            setTimeout(hideList, 160);
        });
    }

    // 2. Cascading dropdown Tỉnh -> Quận -> Phường cho bộ lọc việc làm
    function initGeoCascade() {
        var provSelect = document.getElementById('filterProvinceId');
        var distSelect = document.getElementById('filterDistrictId');
        var wardSelect = document.getElementById('filterWardId');
        if (!provSelect || !distSelect) return;

        function resetSelect(sel, placeholder) {
            if (!sel) return;
            sel.innerHTML = '';
            var opt = document.createElement('option');
            opt.value = '';
            opt.textContent = placeholder;
            sel.appendChild(opt);
        }

        provSelect.addEventListener('change', function () {
            var pid = provSelect.value;
            resetSelect(distSelect, 'Tất cả Quận/Huyện');
            resetSelect(wardSelect, 'Tất cả Phường/Xã');

            // Xóa ProvinceSlug/DistrictSlug ẩn khi người dùng chủ động đổi tỉnh
            var pSlugEl = document.getElementById('hiddenProvinceSlug');
            var dSlugEl = document.getElementById('hiddenDistrictSlug');
            if (pSlugEl) pSlugEl.value = '';
            if (dSlugEl) dSlugEl.value = '';

            if (!pid) return;
            fetch('/api/geo/districts?provinceId=' + encodeURIComponent(pid))
                .then(function (res) { return res.ok ? res.json() : []; })
                .then(function (items) {
                    items.forEach(function (d) {
                        var opt = document.createElement('option');
                        opt.value = d.id;
                        opt.textContent = d.name;
                        distSelect.appendChild(opt);
                    });
                })
                .catch(function () { });
        });

        distSelect.addEventListener('change', function () {
            if (!wardSelect) return;
            var did = distSelect.value;
            resetSelect(wardSelect, 'Tất cả Phường/Xã');

            var dSlugEl = document.getElementById('hiddenDistrictSlug');
            if (dSlugEl) dSlugEl.value = '';

            if (!did) return;
            fetch('/api/geo/wards?districtId=' + encodeURIComponent(did))
                .then(function (res) { return res.ok ? res.json() : []; })
                .then(function (items) {
                    items.forEach(function (w) {
                        var opt = document.createElement('option');
                        opt.value = w.id;
                        opt.textContent = w.name;
                        wardSelect.appendChild(opt);
                    });
                })
                .catch(function () { });
        });
    }

    // 3. Chế độ xem Grid / List + Sort change auto submit
    function initListingControls() {
        var form = document.getElementById('jobFilterForm');
        var sortSelect = document.getElementById('toolbarSortBy');
        var hiddenSort = document.getElementById('hiddenSortBy');
        var hiddenViewMode = document.getElementById('hiddenViewMode');

        if (sortSelect && form && hiddenSort) {
            sortSelect.addEventListener('change', function () {
                hiddenSort.value = sortSelect.value;
                form.submit();
            });
        }

        document.querySelectorAll('[data-set-viewmode]').forEach(function (btn) {
            btn.addEventListener('click', function () {
                if (btn.disabled) return;
                var mode = btn.getAttribute('data-set-viewmode');
                if (hiddenViewMode && form) {
                    hiddenViewMode.value = mode;
                    form.submit();
                }
            });
        });
    }

    // 4. Sao chép liên kết chia sẻ tại trang Chi tiết việc làm
    function initShareCopy() {
        var copyBtn = document.getElementById('btnCopyJobLink');
        if (!copyBtn) return;
        copyBtn.addEventListener('click', function () {
            var url = window.location.href;
            if (navigator.clipboard && navigator.clipboard.writeText) {
                navigator.clipboard.writeText(url).then(function () {
                    var orig = copyBtn.innerHTML;
                    copyBtn.innerHTML = '<i class="bi bi-check2 me-1"></i>Đã sao chép';
                    setTimeout(function () { copyBtn.innerHTML = orig; }, 2000);
                });
            }
        });
    }

    // 5. Filter drawer (tương thích Bootstrap 5.1 cho di động)
    function initFilterDrawer() {
        var drawer = document.getElementById('filterOffcanvas');
        var backdrop = document.getElementById('filterDrawerBackdrop');
        var openBtn = document.getElementById('btnOpenFilterDrawer');
        var closeBtn = document.getElementById('btnCloseFilterDrawer');
        if (!drawer || !openBtn) return;

        function openDrawer() {
            drawer.classList.add('show');
            if (backdrop) backdrop.classList.add('show');
            document.body.style.overflow = 'hidden';
        }

        function closeDrawer() {
            drawer.classList.remove('show');
            if (backdrop) backdrop.classList.remove('show');
            document.body.style.overflow = '';
        }

        openBtn.addEventListener('click', openDrawer);
        if (closeBtn) closeBtn.addEventListener('click', closeDrawer);
        if (backdrop) backdrop.addEventListener('click', closeDrawer);
        document.addEventListener('keydown', function (e) {
            if (e.key === 'Escape' && drawer.classList.contains('show')) {
                closeDrawer();
            }
        });
    }

    document.addEventListener('DOMContentLoaded', function () {
        initKeywordSuggest('heroKeywordInput', 'heroSuggestList', 'heroSearchForm');
        initKeywordSuggest('filterKeyword', 'listingSuggestList', null);
        initGeoCascade();
        initListingControls();
        initShareCopy();
        initFilterDrawer();
    });
})();
