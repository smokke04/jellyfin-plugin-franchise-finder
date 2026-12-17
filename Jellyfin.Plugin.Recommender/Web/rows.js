// Jellyfin Recommender: renders "More from <Franchise>" and "More like this" on item detail pages,
// and the per-user home rows (next in your franchises, top picks, because you watched).
// Injected into jellyfin-web's index.html through the File Transformation plugin.
(function () {
    'use strict';
    if (window.__jellyfinRecommender) {
        return;
    }
    window.__jellyfinRecommender = true;

    var ROW_ATTR = 'data-recommender-row';
    var pending = null;

    var style = document.createElement('style');
    // Our "More like this" replaces the built-in one.
    style.textContent = '.itemDetailPage[data-recommender-active] #similarCollapsible { display: none !important; }';
    document.head.appendChild(style);

    function currentItemId() {
        var hash = window.location.hash || '';
        if (hash.indexOf('#/details') !== 0) {
            return null;
        }
        return new URLSearchParams(hash.split('?')[1] || '').get('id');
    }

    function visibleDetailPage() {
        var pages = document.querySelectorAll('.itemDetailPage');
        for (var i = 0; i < pages.length; i++) {
            if (!pages[i].classList.contains('hide')) {
                return pages[i];
            }
        }
        return null;
    }

    function escapeHtml(s) {
        return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) {
            return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c];
        });
    }

    function cardHtml(api, item, index) {
        var serverId = item.ServerId || api.serverId();
        var href = '#/details?id=' + encodeURIComponent(item.Id) + '&serverId=' + encodeURIComponent(serverId);
        var tag = item.ImageTags && item.ImageTags.Primary;
        var img = tag ? api.getScaledImageUrl(item.Id, { type: 'Primary', maxWidth: 300, tag: tag }) : '';
        var played = item.UserData && item.UserData.Played;
        var year = item.ProductionYear ? String(item.ProductionYear) : '';
        return '<div class="card overflowPortraitCard card-hoverable card-withuserdata" data-index="' + index + '"'
            + ' data-id="' + escapeHtml(item.Id) + '" data-serverid="' + escapeHtml(serverId) + '"'
            + ' data-type="' + escapeHtml(item.Type) + '" data-mediatype="' + escapeHtml(item.MediaType || '') + '"'
            + ' data-isfolder="' + (item.IsFolder ? 'true' : 'false') + '" data-action="link">'
            + '<div class="cardBox cardBox-bottompadded">'
            + '<div class="cardScalable">'
            + '<div class="cardPadder cardPadder-overflowPortrait"></div>'
            + '<a href="' + href + '" data-action="link" class="cardImageContainer coveredImage cardContent itemAction"'
            + ' aria-label="' + escapeHtml(item.Name) + '"'
            + (img ? ' style="background-image:url(\'' + img.replace(/'/g, '%27') + '\')"' : '') + '>'
            + (img ? '' : '<span class="cardText cardDefaultText">' + escapeHtml(item.Name) + '</span>')
            + '</a>'
            + (played ? '<div class="cardIndicators"><div class="playedIndicator indicator"><span class="material-icons indicatorIcon check" aria-hidden="true"></span></div></div>' : '')
            + '</div>'
            + '<div class="cardText cardTextCentered cardText-first"><bdi>' + escapeHtml(item.Name) + '</bdi></div>'
            + '<div class="cardText cardTextCentered cardText-secondary"><bdi>' + escapeHtml(year) + '</bdi></div>'
            + '</div></div>';
    }

    function rowHtml(api, row, extraClass, titleExtra) {
        return '<div class="verticalSection ' + (extraClass || 'detailVerticalSection') + '" ' + ROW_ATTR + '="' + escapeHtml(row.Kind) + '">'
            + '<h2 class="sectionTitle sectionTitle-cards padded-left padded-right">' + escapeHtml(row.Title) + (titleExtra || '') + '</h2>'
            + '<div is="emby-scroller" class="padded-top-focusscale padded-bottom-focusscale" data-centerfocus="true">'
            + '<div is="emby-itemscontainer" class="scrollSlider focuscontainer-x itemsContainer">'
            + row.Items.map(function (item, i) { return cardHtml(api, item, i); }).join('')
            + '</div></div></div>';
    }

    function clear(page) {
        page.querySelectorAll('[' + ROW_ATTR + ']').forEach(function (e) { e.remove(); });
        page.removeAttribute('data-recommender-active');
    }

    var HOME_TTL = 60000;

    function renderHome() {
        var hash = window.location.hash || '';
        if (hash && hash !== '#/' && hash.indexOf('#/home') !== 0) {
            return;
        }
        var page = document.querySelector('#indexPage:not(.hide)');
        var tab = page && page.querySelector('#homeTab');
        var sections = tab && tab.querySelector('.sections');
        var api = window.ApiClient;
        if (!sections || !api) {
            return;
        }
        var box = tab.querySelector('[data-recommender-home]');
        if (box && Date.now() - Number(box.getAttribute('data-loaded') || 0) < HOME_TTL) {
            return;
        }
        if (!box) {
            box = document.createElement('div');
            box.setAttribute('data-recommender-home', '');
            sections.parentNode.insertBefore(box, sections);
        }
        box.setAttribute('data-loaded', String(Date.now()));
        api.getJSON(api.getUrl('Recommender/Home')).then(function (rows) {
            box.innerHTML = (rows || []).map(function (row) {
                var hide = row.Kind === 'nextup'
                    ? ' <button type="button" is="paper-icon-button-light" class="recommender-hide-nextup" title="Hide this row" style="font-size:0.6em;vertical-align:middle;opacity:0.6">✕</button>'
                    : '';
                return rowHtml(api, row, 'section0 homeSection', hide);
            }).join('');
            var btn = box.querySelector('.recommender-hide-nextup');
            if (btn) {
                btn.addEventListener('click', function () {
                    api.ajax({ type: 'POST', url: api.getUrl('Recommender/Settings'), data: JSON.stringify({ NextUp: false }), contentType: 'application/json' })
                        .then(function () { var r = box.querySelector('[' + ROW_ATTR + '="nextup"]'); if (r) { r.remove(); } });
                });
            }
        }, function (err) {
            box.removeAttribute('data-loaded');
            console.warn('Recommender: could not load home rows', err);
        });
    }

    function render() {
        renderHome();
        renderDetail();
    }

    function renderDetail() {
        var id = currentItemId();
        var page = visibleDetailPage();
        var api = window.ApiClient;
        if (!id || !page || !api || page.getAttribute('data-recommender-for') === id) {
            return;
        }
        page.setAttribute('data-recommender-for', id);
        clear(page);

        api.getJSON(api.getUrl('Recommender/Items/' + id + '/Rows')).then(function (rows) {
            if (currentItemId() !== id || page.getAttribute('data-recommender-for') !== id) {
                return; // navigated away meanwhile
            }
            clear(page);
            if (!rows || !rows.length) {
                return;
            }
            var anchor = page.querySelector('#similarCollapsible');
            var html = rows.map(function (row) { return rowHtml(api, row); }).join('');
            if (anchor) {
                anchor.insertAdjacentHTML('beforebegin', html);
            } else {
                var content = page.querySelector('.detailPageContent') || page;
                content.insertAdjacentHTML('beforeend', html);
            }
            if (rows.some(function (r) { return r.Kind === 'similar'; })) {
                page.setAttribute('data-recommender-active', '');
            }
        }, function (err) {
            page.removeAttribute('data-recommender-for');
            console.warn('Recommender: could not load rows', err);
        });
    }

    function schedule() {
        if (pending) {
            return;
        }
        pending = setTimeout(function () {
            pending = null;
            render();
        }, 150);
    }

    window.addEventListener('hashchange', function () {
        document.querySelectorAll('[data-recommender-home]').forEach(function (b) { b.setAttribute('data-loaded', '0'); });
        document.querySelectorAll('.itemDetailPage[data-recommender-for]').forEach(function (p) {
            p.removeAttribute('data-recommender-for');
        });
        schedule();
    });
    document.addEventListener('viewshow', schedule, true);
    new MutationObserver(schedule).observe(document.body, { childList: true, subtree: true, attributes: true, attributeFilter: ['class'] });
    schedule();
})();
