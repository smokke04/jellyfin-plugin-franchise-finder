// Jellyfin Recommender: renders "More from <Franchise>" and "More like this" on item detail pages,
// and the per-user home rows (next in your franchises, top picks, because you watched).
// Injected into jellyfin-web's index.html through the File Transformation plugin.
//
// Rows should appear together with the page, so data is fetched before it is needed: when the URL changes,
// when a card is hovered or focused, and for the home screen on load (shown from the last visit at once).
(function () {
    'use strict';
    if (window.__jellyfinRecommender) {
        return;
    }
    window.__jellyfinRecommender = true;

    var ROW_ATTR = 'data-recommender-row';
    var TTL = 60000;
    var HOME_URL = 'Recommender/Home';
    var cache = {}; // url -> { t, promise, data }
    var frame = 0;

    var style = document.createElement('style');
    // Our "More like this" replaces the built-in one.
    // Our franchise row replaces the built-in "Collections" section.
    style.textContent = '.itemDetailPage[data-recommender-active] #similarCollapsible,'
        + ' .itemDetailPage[data-recommender-franchise] #collectionsCollapsible { display: none !important; }'
        // Our combined Continue Watching row replaces jellyfin's own "Continue Watching" and "Next Up" sections
        // (the only ones that watch video playback). They stay enabled in the home layout for apps that ship
        // their own jellyfin-web, such as the Samsung Tizen app, where this script never runs.
        + ' .homeSectionsContainer:has(> [data-recommender-home]) > .verticalSection:not([' + ROW_ATTR + '])'
        + ':has(.itemsContainer[data-monitor^="videoplayback"]) { display: none !important; }'
        // Red ✕ on Continue Watching cards, shown with the hover overlay.
        + ' .recommender-hide-continue { position: absolute; top: 0.45em; right: 0.45em; z-index: 3; width: 1.9em; height: 1.9em;'
        + ' padding: 0; border: 0; border-radius: 50%; background: #d32f2f; color: #fff; cursor: pointer; display: flex;'
        + ' align-items: center; justify-content: center; box-shadow: 0 1px 4px rgba(0,0,0,.5); }'
        + ' .recommender-hide-continue:hover { background: #f44336; transform: scale(1.08); }'
        + ' .recommender-hide-continue .material-icons { font-size: 1.25em; }';
    document.head.appendChild(style);

    function apiClient() {
        var api = window.ApiClient;
        return api && api.getCurrentUserId && api.getCurrentUserId() ? api : null;
    }

    function rowsUrl(id) {
        return 'Recommender/Items/' + id + '/Rows';
    }

    function homeStorageKey(api) {
        return 'recommender-home-' + api.getCurrentUserId();
    }

    function imageUrl(api, item) {
        var tag = item.ImageTags && item.ImageTags.Primary;
        return tag ? api.getScaledImageUrl(item.Id, { type: 'Primary', maxWidth: 300, tag: tag }) : '';
    }

    function preloadImages(api, rows) {
        (rows || []).forEach(function (row) {
            row.Items.slice(0, 10).forEach(function (item) {
                var url = imageUrl(api, item);
                if (url) {
                    new Image().src = url;
                }
            });
        });
    }

    function load(url) {
        var api = apiClient();
        if (!api) {
            return null;
        }
        var key = api.getCurrentUserId() + '|' + url; // never show one user's rows to another after a user switch
        var entry = cache[key];
        if (entry && Date.now() - entry.t < TTL) {
            return entry;
        }
        entry = { t: Date.now(), data: null, promise: null };
        entry.promise = api.getJSON(api.getUrl(url)).then(function (data) {
            entry.data = data || [];
            preloadImages(api, entry.data);
            if (url === HOME_URL) {
                try {
                    localStorage.setItem(homeStorageKey(api), JSON.stringify(entry.data));
                } catch (e) { /* storage unavailable */ }
            }
            return entry.data;
        }, function (err) {
            delete cache[key];
            throw err;
        });
        cache[key] = entry;
        return entry;
    }

    function currentItemId() {
        var hash = window.location.hash || '';
        if (hash.indexOf('#/details') !== 0) {
            return null;
        }
        return new URLSearchParams(hash.split('?')[1] || '').get('id');
    }

    function isHome() {
        var hash = window.location.hash || '';
        return !hash || hash === '#/' || hash.indexOf('#/home') === 0;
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

    function isTv() {
        return document.documentElement.classList.contains('layout-tv');
    }

    // Same markup as jellyfin-web 12.4's cardBuilder, so themes, hover overlays (play, ✓, ♥, ⋮) and TV focus
    // behave exactly like the native rows. TV layout: the card is a focusable <button> without overlay buttons.
    function cardMarkup(api, item, index, o) {
        var serverId = item.ServerId || api.serverId();
        var id = escapeHtml(item.Id);
        var href = '#/details?id=' + encodeURIComponent(item.Id) + '&amp;serverId=' + encodeURIComponent(serverId);
        var ud = item.UserData || {};
        var bg = o.img ? ' style="background-image:url(\'' + o.img.replace(/'/g, '%27') + '\')"' : '';
        var icon = '<span class="cardImageIcon material-icons ' + (item.Type === 'Movie' ? 'movie' : 'tv') + '" aria-hidden="true"></span>';
        var data = ' data-index="' + index + '" data-isfolder="' + (item.IsFolder ? 'true' : 'false') + '"'
            + ' data-serverid="' + escapeHtml(serverId) + '" data-id="' + id + '" data-type="' + escapeHtml(item.Type) + '"'
            + ' data-mediatype="' + escapeHtml(item.MediaType || '') + '" data-context="home"';
        var extras = (ud.Played ? '<div class="cardIndicators"><div class="playedIndicator indicator"><span class="material-icons indicatorIcon check" aria-hidden="true"></span></div></div>' : '')
            + (o.progress ? '<div class="innerCardFooter fullInnerCardFooter innerCardFooterClear"><div class="itemProgressBar"><div class="itemProgressBarForeground" style="width:' + Math.round(o.progress) + '%;"></div></div></div>' : '');
        var second = '<div class="cardText cardTextCentered cardText-secondary"><bdi>' + escapeHtml(o.second) + '</bdi></div>';
        if (isTv()) {
            return '<button type="button"' + data + ' data-action="link" class="card ' + o.shape + 'Card show-focus show-animation card-withuserdata itemAction" aria-label="' + escapeHtml(o.first) + '">'
                + '<div class="cardBox cardBox-bottompadded"><div class="cardScalable">'
                + '<div class="cardPadder cardPadder-' + o.shape + '">' + icon + '</div>'
                + '<div class="cardImageContainer coveredImage cardContent"' + bg + '></div>' + extras
                + '</div><div class="cardText cardTextCentered cardText-first"><bdi>' + escapeHtml(o.first) + '</bdi></div>' + second
                + '</div></button>';
        }
        var btn = ' class="cardOverlayButton cardOverlayButton-hover itemAction paper-icon-button-light emby-button" data-id="' + id + '" data-serverid="' + escapeHtml(serverId) + '" data-itemtype="' + escapeHtml(item.Type) + '"';
        return '<div' + data + ' class="card ' + o.shape + 'Card card-hoverable card-withuserdata">'
            + '<div class="cardBox cardBox-bottompadded"><div class="cardScalable">'
            + '<div class="cardPadder cardPadder-' + o.shape + '">' + icon + '</div>'
            + '<a href="' + href + '" data-action="link" class="cardImageContainer coveredImage cardContent itemAction" aria-label="' + escapeHtml(o.first) + '" role="img"' + bg + '></a>'
            + extras
            + '<div class="cardOverlayContainer itemAction" data-action="link">'
            + (o.hideButton ? '<button type="button" class="recommender-hide-continue" data-id="' + id + '" title="Remove from Continue Watching"><span class="material-icons close" aria-hidden="true"></span></button>' : '')
            + '<button is="paper-icon-button-light" class="cardOverlayButton cardOverlayButton-hover itemAction paper-icon-button-light cardOverlayFab-primary" data-action="resume" title="Play"><span class="material-icons cardOverlayButtonIcon cardOverlayButtonIcon-hover play_arrow" aria-hidden="true"></span></button>'
            + '<div class="cardOverlayButton-br flex">'
            + '<button is="emby-playstatebutton" type="button" data-action="none"' + btn + ' data-played="' + (ud.Played ? 'true' : 'false') + '" title="Mark played"><span class="material-icons cardOverlayButtonIcon cardOverlayButtonIcon-hover check playstatebutton-icon-' + (ud.Played ? 'played' : 'unplayed') + '" aria-hidden="true"></span></button>'
            + '<button is="emby-ratingbutton" type="button" data-action="none"' + btn + ' data-likes="" data-isfavorite="' + (ud.IsFavorite ? 'true' : 'false') + '" title="Add to favorites"><span class="material-icons cardOverlayButtonIcon cardOverlayButtonIcon-hover favorite" aria-hidden="true"></span></button>'
            + '<button is="paper-icon-button-light" class="cardOverlayButton cardOverlayButton-hover itemAction paper-icon-button-light" data-action="menu" title="More"><span class="material-icons cardOverlayButtonIcon cardOverlayButtonIcon-hover more_vert" aria-hidden="true"></span></button>'
            + '</div></div>'
            + '</div>'
            + '<div class="cardText cardTextCentered cardText-first"><bdi><a href="' + href + '" data-id="' + id + '" data-serverid="' + escapeHtml(serverId) + '" data-type="' + escapeHtml(item.Type) + '" data-isfolder="' + (item.IsFolder ? 'true' : 'false') + '" class="itemAction textActionButton" title="' + escapeHtml(o.first) + '" data-action="link">' + escapeHtml(o.first) + '</a></bdi></div>'
            + second
            + '</div></div>';
    }

    function cardHtml(api, item, index) {
        return cardMarkup(api, item, index, {
            shape: 'overflowPortrait',
            img: imageUrl(api, item),
            first: item.Name,
            second: item.ProductionYear ? String(item.ProductionYear) : '',
        });
    }

    // Continue Watching: wide cards like jellyfin-web's own (series thumb, else backdrop, else poster), with progress.
    function wideImageUrl(api, item) {
        if (item.ImageTags && item.ImageTags.Thumb) {
            return api.getScaledImageUrl(item.Id, { type: 'Thumb', maxWidth: 500, tag: item.ImageTags.Thumb });
        }
        if (item.ParentThumbItemId && item.ParentThumbImageTag) {
            return api.getScaledImageUrl(item.ParentThumbItemId, { type: 'Thumb', maxWidth: 500, tag: item.ParentThumbImageTag });
        }
        if (item.BackdropImageTags && item.BackdropImageTags.length) {
            return api.getScaledImageUrl(item.Id, { type: 'Backdrop', maxWidth: 500, tag: item.BackdropImageTags[0] });
        }
        if (item.ParentBackdropItemId && item.ParentBackdropImageTags && item.ParentBackdropImageTags.length) {
            return api.getScaledImageUrl(item.ParentBackdropItemId, { type: 'Backdrop', maxWidth: 500, tag: item.ParentBackdropImageTags[0] });
        }
        return imageUrl(api, item);
    }

    function wideCardHtml(api, item, index) {
        var isEpisode = item.Type === 'Episode';
        return cardMarkup(api, item, index, {
            shape: 'overflowBackdrop',
            img: wideImageUrl(api, item),
            first: isEpisode ? item.SeriesName : item.Name,
            second: isEpisode
                ? 'S' + (item.ParentIndexNumber || 0) + ':E' + (item.IndexNumber || 0) + (item.Name ? ' - ' + item.Name : '')
                : (item.ProductionYear ? String(item.ProductionYear) : ''),
            progress: item.UserData && item.UserData.PlayedPercentage,
            hideButton: true,
        });
    }

    function rowHtml(api, row, extraClass, titleExtra) {
        return '<div class="verticalSection ' + (extraClass || 'detailVerticalSection') + '" ' + ROW_ATTR + '="' + escapeHtml(row.Kind) + '">'
            + '<h2 class="sectionTitle sectionTitle-cards padded-left padded-right">' + escapeHtml(row.Title) + (titleExtra || '') + '</h2>'
            + '<div is="emby-scroller" class="padded-top-focusscale padded-bottom-focusscale" data-centerfocus="true">'
            + '<div is="emby-itemscontainer" class="scrollSlider focuscontainer-x itemsContainer">'
            + row.Items.map(function (item, i) { return row.Kind === 'continue' ? wideCardHtml(api, item, i) : cardHtml(api, item, i); }).join('')
            + '</div></div></div>';
    }

    // ---- Detail pages ----

    function clearDetail(page) {
        page.querySelectorAll('[' + ROW_ATTR + ']').forEach(function (e) { e.remove(); });
        page.removeAttribute('data-recommender-active');
        page.removeAttribute('data-recommender-franchise');
    }

    function drawDetail(api, page, rows) {
        clearDetail(page);
        if (!rows || !rows.length) {
            return;
        }
        var html = rows.map(function (row) { return rowHtml(api, row); }).join('');
        var anchor = page.querySelector('#similarCollapsible');
        if (anchor) {
            anchor.insertAdjacentHTML('beforebegin', html);
        } else {
            (page.querySelector('.detailPageContent') || page).insertAdjacentHTML('beforeend', html);
        }
        if (rows.some(function (r) { return r.Kind === 'similar'; })) {
            page.setAttribute('data-recommender-active', '');
        }
        if (rows.some(function (r) { return r.CoversFranchise; })) {
            page.setAttribute('data-recommender-franchise', '');
        }
    }

    function renderDetail() {
        var id = currentItemId();
        var page = id && visibleDetailPage();
        var api = apiClient();
        if (!page || !api || page.getAttribute('data-recommender-for') === id) {
            return;
        }
        var entry = load(rowsUrl(id));
        if (!entry) {
            return;
        }
        page.setAttribute('data-recommender-for', id);
        if (entry.data) {
            drawDetail(api, page, entry.data); // prefetched: drawn in the same frame as the page
            return;
        }
        clearDetail(page);
        entry.promise.then(function (rows) {
            if (currentItemId() === id && page.getAttribute('data-recommender-for') === id) {
                drawDetail(api, page, rows);
            }
        }, function (err) {
            page.removeAttribute('data-recommender-for');
            console.warn('Recommender: could not load rows', err);
        });
    }

    // ---- Home ----

    function drawHome(api, box, rows) {
        var json = (isTv() ? 'tv:' : '') + JSON.stringify(rows || []);
        if (box.getAttribute('data-json') === json) {
            return;
        }
        box.setAttribute('data-json', json);
        box.innerHTML = (rows || []).map(function (row) {
            return rowHtml(api, row, 'section0 homeSection');
        }).join('');
    }

    // ---- Settings → Home: the personal "Next in your franchises" switch ----

    function renderSettings() {
        if ((window.location.hash || '').indexOf('#/mypreferenceshome') !== 0) {
            return;
        }
        var container = document.querySelector('#homeScreenPreferencesPage:not(.hide) .homeScreenSettingsContainer');
        var api = apiClient();
        // jellyfin-web fills the container after the page is shown; add ours once its form is there.
        if (!container || !api || !container.firstElementChild || container.querySelector('[data-recommender-settings]')) {
            return;
        }
        var form = container.querySelector('form') || container;
        form.insertAdjacentHTML('afterbegin', '<div class="verticalSection verticalSection-extrabottompadding" data-recommender-settings>'
            + '<h2 class="sectionTitle">Franchise Finder</h2>'
            + '<div class="checkboxContainer checkboxContainer-withDescription">'
            + '<label><input type="checkbox" is="emby-checkbox" class="recommender-nextup" /><span>Show "Next in your franchises"</span></label>'
            + '<div class="fieldDescription checkboxFieldDescription">The next film or series of each franchise you have started, at the top of the home screen and first in your recommendations playlist. Saved immediately.</div>'
            + '</div></div>');
        var box = form.querySelector('.recommender-nextup');
        box.disabled = true;
        api.getJSON(api.getUrl('Recommender/Settings')).then(function (settings) {
            box.checked = !!settings.NextUp;
            box.disabled = false;
        });
        box.addEventListener('change', function (e) {
            e.stopPropagation(); // not part of jellyfin's own form
            api.ajax({ type: 'POST', url: api.getUrl('Recommender/Settings'), data: JSON.stringify({ NextUp: box.checked }), contentType: 'application/json' })
                .then(function () { delete cache[api.getCurrentUserId() + '|' + HOME_URL]; });
        });
    }

    function renderHome() {
        if (!isHome()) {
            return;
        }
        var page = document.querySelector('#indexPage:not(.hide)');
        var tab = page && page.querySelector('#homeTab');
        var sections = tab && tab.querySelector('.sections');
        var api = apiClient();
        if (!sections || !api) {
            return;
        }
        // Inside jellyfin's sections container, first: banners such as Media Bar push that container down below
        // themselves, so our rows sit right under them. jellyfin-web rebuilds the container on each home load;
        // the box is then recreated here and drawn from cache in the same frame.
        var box = sections.querySelector(':scope > [data-recommender-home]');
        if (!box) {
            box = document.createElement('div');
            box.setAttribute('data-recommender-home', '');
            sections.insertBefore(box, sections.firstChild);
        }
        if (sections.firstChild !== box) {
            sections.insertBefore(box, sections.firstChild);
        }
        var entry = load(HOME_URL);
        if (!entry || box.getAttribute('data-shown') === String(entry.t)) {
            return;
        }
        box.setAttribute('data-shown', String(entry.t));
        if (entry.data) {
            drawHome(api, box, entry.data);
            return;
        }
        if (!box.childElementCount) {
            // First paint from the last visit, so the rows are there at once; replaced when fresh data arrives.
            try {
                var last = localStorage.getItem(homeStorageKey(api));
                if (last) {
                    drawHome(api, box, JSON.parse(last));
                }
            } catch (e) { /* storage unavailable or bad data */ }
        }
        entry.promise.then(function (rows) {
            if (box.isConnected) {
                drawHome(api, box, rows);
            }
        }, function (err) {
            box.removeAttribute('data-shown');
            console.warn('Recommender: could not load home rows', err);
        });
    }

    // ---- Triggers ----

    function render() {
        frame = 0;
        renderHome();
        renderDetail();
        renderSettings();
    }

    function schedule() {
        if (!frame) {
            frame = window.requestAnimationFrame(render);
        }
    }

    function prefetchFromUrl() {
        var id = currentItemId();
        if (id) {
            load(rowsUrl(id));
        } else if (isHome()) {
            load(HOME_URL);
        }
    }

    // Hovering or focusing a card (mouse, or TV remote) fetches its rows before it is opened.
    function prefetchCard(e) {
        var card = e.target && e.target.closest && e.target.closest('[data-id][data-type]');
        var type = card && card.getAttribute('data-type');
        if (type === 'Movie' || type === 'Series' || type === 'Season' || type === 'Episode') {
            load(rowsUrl(card.getAttribute('data-id')));
        }
    }

    window.addEventListener('hashchange', function () {
        prefetchFromUrl();
        document.querySelectorAll('.itemDetailPage[data-recommender-for]').forEach(function (p) {
            p.removeAttribute('data-recommender-for');
        });
        schedule();
    });
    // The ✕ must not also open the card: handled in the capture phase, before jellyfin's own click handling.
    document.addEventListener('click', function (e) {
        var btn = e.target && e.target.closest && e.target.closest('.recommender-hide-continue');
        var api = btn && apiClient();
        if (!btn || !api) {
            return;
        }
        e.preventDefault();
        e.stopPropagation();
        var card = btn.closest('.card');
        api.ajax({ type: 'POST', url: api.getUrl('Recommender/Continue/' + btn.getAttribute('data-id') + '/Hide') }).then(function () {
            delete cache[api.getCurrentUserId() + '|' + HOME_URL];
            try {
                localStorage.removeItem(homeStorageKey(api));
            } catch (err) { /* storage unavailable */ }
            if (card) {
                var row = card.closest('[' + ROW_ATTR + ']');
                card.remove();
                if (row && !row.querySelector('.card')) {
                    row.remove();
                }
            }
        }, function (err) {
            console.warn('Recommender: could not remove from Continue Watching', err);
        });
    }, true);
    document.addEventListener('pointerover', prefetchCard, { passive: true });
    document.addEventListener('focusin', prefetchCard);
    document.addEventListener('viewshow', schedule, true);
    new MutationObserver(schedule).observe(document.body, { childList: true, subtree: true, attributes: true, attributeFilter: ['class'] });
    prefetchFromUrl();
    schedule();
})();
