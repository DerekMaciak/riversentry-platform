// Leaflet map of towers. Each state has its own shape, symbol and border, not only a colour.
// On the website nearby pins are grouped and the map opens on the alarms (mapClusters.js). The released store app,
// which has no data-look on <html>, gets every pin and the whole map, as it always has.
import { levels, level, rank, cluster, tally, describe, opening, alarmed } from './mapClusters.js';

const maps = {};

const symbols = { alarm: '!', drill: 'D', armed: '✓', offline: '', unknown: '?', unmonitored: '–' };

// Names are typed by people: never let one become markup.
function escapeHtml(value) {
    return String(value).replace(/[&<>"']/g, c => `&#${c.charCodeAt(0)};`);
}

const grouped = () => document.documentElement.dataset.look === 'new';

/** The Leaflet map drawn in that element, for a page that adds to it. */
export function getMap(mapId) {
    return maps[mapId]?.map;
}

// padding: { tl: [x, y], br: [x, y] } keeps the opening view clear of what a page lays over the map.
export function showMarkers(mapId, markers, fit, padding, refocus) {
    const element = document.getElementById(mapId);
    if (!element || !window.L) return;

    let instance = maps[mapId];
    if (instance && instance.map.getContainer() !== element) {
        instance.map.remove();
        instance = null;
    }
    if (!instance) {
        const options = { zoomControl: true, attributionControl: true };
        if (grouped() && window.matchMedia('(prefers-reduced-motion: reduce)').matches) {
            Object.assign(options, { zoomAnimation: false, fadeAnimation: false, markerZoomAnimation: false });
        }
        // Part steps of zoom, so that "all towers" fills the window and not a quarter of it.
        if (grouped()) Object.assign(options, { zoomSnap: 0.25 });
        const map = L.map(element, options);
        L.tileLayer('https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png', {
            attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a>',
            maxZoom: 19
        }).addTo(map);
        instance = maps[mapId] = { map, layer: L.layerGroup().addTo(map), grouped: grouped() };
        fit = true;
        if (instance.grouped) setUpGroups(instance);
    }

    if (instance.grouped) {
        instance.padding = padding;
        if (refocus) instance.moved = false;
        showGroups(instance, markers, fit);
        return;
    }

    instance.layer.clearLayers();
    for (const tower of markers) pin(tower).addTo(instance.layer);

    if (fit && markers.length) {
        instance.map.fitBounds(L.latLngBounds(markers.map(m => [m.lat, m.lng])).pad(0.1), { maxZoom: 14 });
    }
}

function pin(tower, concern) {
    // Website only: a tower nothing is ever heard from is not drawn as one that says it is armed.
    const quiet = grouped() && tower.unmonitored && !concern && tower.css.split(' ')[0] === 'armed';
    const kind = concern ? 'concern' : quiet ? 'unmonitored' : tower.css.split(' ')[0];
    // A made-up alarm is drawn apart from a real one (website only).
    const madeUp = grouped() && kind === 'alarm' && tower.demo;
    const word = madeUp ? 'SIMULATED ALARM' : concern ?? (quiet ? 'Armed, not monitored' : tower.stateWord);
    const label = `${tower.name}, ${word}${tower.trigger ? `, ${tower.trigger}` : ''}`;
    const marker = L.marker([tower.lat, tower.lng], {
        icon: L.divIcon({
            className: `device-marker marker-${kind}${madeUp ? ' marker-sim' : ''}`,
            html: `<span class="shape"><span>${concern ? '✕' : symbols[kind] ?? '?'}</span></span>`
                + (tower.trigger ? '<span class="trigger-mark" aria-hidden="true">▲</span>' : ''),
            iconSize: [48, 48],
            iconAnchor: [24, 24],
            popupAnchor: [0, -16]
        }),
        title: label,
        alt: label,
        // An alarm is never hidden under another marker, and a real one never under a simulated one.
        zIndexOffset: kind === 'alarm' ? (tower.demo ? 1500 : 3000) : kind === 'drill' ? 1000 : 0
    });
    const popup = document.createElement('div');
    popup.className = 'map-popup';
    popup.innerHTML = `<strong>${escapeHtml(tower.name)}</strong>
        <span>${escapeHtml(tower.familyName)}</span>
        <span><b>${escapeHtml(word)}</b> · ${escapeHtml(tower.age)}</span>`
        + (tower.trigger ? `<span><b>▲ ${escapeHtml(tower.trigger)}</b></span>` : '');
    popup.appendChild(openButton(tower, 'Open tower'));
    marker.bindPopup(popup);
    return marker;
}

function openButton(tower, text) {
    const open = document.createElement('button');
    open.type = 'button';
    open.className = 'btn';
    open.textContent = text;
    open.addEventListener('click', () => window.rsOpenTower(tower.id));
    return open;
}

// ---- Website only, from here on ----

const bounds = towers => L.latLngBounds(towers.map(t => [t.lat, t.lng]));

const wordFor = tower => level(tower) === 2 ? tower.concern : tower.unmonitored ? 'Armed, not monitored' : tower.stateWord;

function setUpGroups(instance) {
    const { map } = instance;
    instance.shown = new Map();

    const control = L.control({ position: 'topright' });
    control.onAdd = () => {
        const box = L.DomUtil.create('div', 'map-views');
        const button = (text, action) => {
            const b = L.DomUtil.create('button', 'btn', box);
            b.type = 'button';
            b.textContent = text;
            b.addEventListener('click', () => { instance.moved = true; action(); });
            return b;
        };
        instance.alarmsButton = button('Zoom to alarms', () => fitTo(instance, alarmed(instance.towers)));
        button('Zoom to all', () => fitTo(instance, instance.towers));
        instance.outside = L.DomUtil.create('p', 'map-outside', box);
        instance.outside.setAttribute('role', 'status');
        L.DomEvent.disableClickPropagation(box);
        L.DomEvent.disableScrollPropagation(box);
        return box;
    };
    control.addTo(map);

    map.on('zoomend', () => draw(instance));
    map.on('moveend', () => sayOutside(instance));
    // Once a person has moved the map it is left where they put it.
    for (const type of ['pointerdown', 'wheel', 'keydown']) {
        map.getContainer().addEventListener(type, () => { instance.moved = true; }, { passive: true });
    }
}

function fitTo(instance, towers) {
    if (towers.length) instance.map.fitBounds(bounds(towers), {
        paddingTopLeft: instance.padding?.tl ?? [56, 100], paddingBottomRight: instance.padding?.br ?? [56, 48], maxZoom: 14
    });
}

function showGroups(instance, towers, fit) {
    instance.towers = towers;
    const alarming = towers.filter(t => level(t) === 0).map(t => t.id).sort().join();
    // A new alarm brings the map to it, unless somebody is looking somewhere on purpose.
    const newAlarm = alarming !== '' && alarming !== instance.alarming && !instance.moved;
    instance.alarming = alarming;
    instance.alarmsButton.hidden = !towers.some(t => level(t) <= 1);
    if ((fit || newAlarm) && towers.length) fitTo(instance, opening(towers));
    draw(instance);
    sayOutside(instance);
}

function sayOutside(instance) {
    if (!instance.towers || !instance.map._loaded) return;
    const view = instance.map.getBounds();
    const away = instance.towers.filter(t => !view.contains([t.lat, t.lng]));
    const alarms = away.filter(t => level(t) === 0 && !t.demo).length;
    const made = away.filter(t => level(t) === 0 && t.demo).length;
    const text = away.length === 0 ? ''
        : `${away.length} ${away.length === 1 ? 'tower' : 'towers'} outside this view`
            + (alarms ? `, ${alarms} in alarm` : '') + (made ? `, ${made} in simulated alarm` : '');
    if (instance.outside.textContent !== text) instance.outside.textContent = text;
    instance.outside.classList.toggle('alarm', alarms > 0);
}

// Only what has changed is redrawn, so that an open list and the keyboard's place survive a refresh.
function draw(instance) {
    const { map, layer, shown } = instance;
    if (!instance.towers || !map._loaded) return;

    const zoom = map.getZoom();
    const groups = cluster(instance.towers, t => map.project([t.lat, t.lng], zoom), zoom >= 17 ? 36 : 96);
    const focused = [...shown.values()].find(x => x.marker.getElement() === document.activeElement);

    const wanted = new Map(groups.map(g => [g.members.length === 1
        ? JSON.stringify(g.lead)
        : g.members.map(t => `${t.id}:${rank(t)}:${wordFor(t)}`).join(), g]));
    for (const [key, item] of shown) {
        if (!wanted.has(key)) {
            layer.removeLayer(item.marker);
            shown.delete(key);
        }
    }
    // Added most urgent first, so that it is also first for the keyboard.
    for (const [key, group] of wanted) {
        if (shown.has(key)) continue;
        const marker = group.members.length === 1
            ? pin(group.lead, level(group.lead) === 2 ? group.lead.concern : null)
            : groupMarker(instance, group);
        // The element may be made only later (before the map's first view), so the name is given as it is added.
        marker.on('add', () => marker.getElement().setAttribute('aria-label', marker.options.alt));
        marker.addTo(layer);
        shown.set(key, { marker, members: group.members });
    }

    if (focused) {
        const next = [...shown.values()].find(x => x.members.some(t => t.id === focused.members[0].id));
        next?.marker.getElement()?.focus({ preventScroll: true });
    }
}

// An alarm or a drill in a group decides how the group looks. Otherwise it looks like most of its members, so that a
// few to check do not make a hundred good towers look broken; those to check, and those not known, are named on it.
function groupMarker(instance, group) {
    const { members, lead } = group;
    const counts = tally(members);
    const worst = counts.findIndex(n => n > 0);
    const urgent = levels[worst].key === 'alarm' || levels[worst].key === 'drill';
    // The most common level; of two as common, the worse.
    const most = urgent ? worst : counts.indexOf(Math.max(...counts));
    const look = levels[most];
    const real = members.some(t => level(t) === worst && !t.demo);
    const named = urgent ? [worst] : counts.map((n, i) => n && levels[i].chip ? i : -1).filter(i => i >= 0);
    const madeUp = levels[worst].key === 'alarm' && !real;
    // Real and made-up alarms are never added together.
    const made = members.filter(t => level(t) === 0 && t.demo).length;
    const chips = named.map(i => i !== 0 ? `${counts[i]} ${levels[i].chip}`
        : [counts[0] - made ? `${counts[0] - made} ALARM` : '', made ? `${made} SIM ALARM` : ''].filter(Boolean).join(', '));
    // The name begins with the words on the marker, so that saying what is seen finds it.
    const label = `${chips.map(c => `${c}, `).join('')}${describe(members)}. Show these towers.`;
    const marker = L.marker([lead.lat, lead.lng], {
        icon: L.divIcon({
            className: `tower-cluster cluster-${look.key} worst-${levels[worst].key}${madeUp ? ' cluster-sim' : ''}`,
            // The word comes first in the page and is drawn below (look.css).
            // Drawn from the bottom up: the worst is nearest the bubble.
            html: named.map((i, n) => `<span class="chip-word chip-${levels[i].key}">${chips[n]}</span> `).reverse().join('')
                + `<span class="bubble" data-symbol="${look.symbol}"><b>${members.length}</b></span>`,
            iconSize: [56, 56],
            iconAnchor: [28, 28]
        }),
        title: label,
        alt: label,
        zIndexOffset: worst === 0 ? (real ? 4000 : 2000) : worst === 1 ? 1200 : (5 - worst) * 100
    });
    marker.on('click', () => expand(instance, group, false));
    marker.on('keydown', e => {
        const key = e.originalEvent.key;
        if (key !== 'Enter' && key !== ' ') return;
        L.DomEvent.preventDefault(e.originalEvent);
        instance.moved = true;
        expand(instance, group, true);
    });
    return marker;
}

// Zooms in until the group comes apart; towers on the same spot are listed instead.
function expand(instance, group, byKeyboard) {
    const { map } = instance;
    const area = bounds(group.members);
    const deepest = 18;
    const spread = map.project(area.getNorthWest(), deepest).distanceTo(map.project(area.getSouthEast(), deepest));
    if (spread >= 36 && map.getZoom() < deepest) {
        const zoom = Math.min(deepest, Math.max(map.getZoom() + 1, map.getBoundsZoom(area, false, L.point(112, 112))));
        // The group's marker goes; the map keeps the keyboard, and Tab goes on to what it came apart into.
        if (byKeyboard) map.getContainer().focus({ preventScroll: true });
        map.setView(area.getCenter(), zoom);
        return;
    }

    const list = document.createElement('div');
    list.className = 'map-popup';
    list.setAttribute('role', 'group');
    list.setAttribute('aria-label', describe(group.members));
    for (const tower of group.members) list.appendChild(openButton(tower, `${tower.name}, ${wordFor(tower)}`));
    const back = document.activeElement;
    const popup = L.popup({ maxHeight: 220 }).setLatLng([group.lead.lat, group.lead.lng]).setContent(list);
    popup.openOn(map);
    popup.getElement().addEventListener('keydown', e => {
        if (e.key !== 'Escape') return;
        e.stopPropagation();
        map.closePopup(popup);
        back?.focus();
    });
    if (byKeyboard) list.querySelector('button').focus({ preventScroll: true });
}

export function destroyMap(mapId) {
    if (maps[mapId]) {
        maps[mapId].map.remove();
        delete maps[mapId];
    }
}
