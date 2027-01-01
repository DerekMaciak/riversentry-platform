// The map half of the follow-list picker. A marker says by its symbol, not only its colour, whether the tower
// is chosen (✓), can be chosen (+) or cannot (×). Tapping one that can be chosen toggles it.
import { drawRiver as drawWater, placeLabels } from './riverLines.js';

const maps = {};
// Towers that are only scenery are drawn from this zoom in, so that hundreds of them do not pile up.
const closeUp = 13;

function open(mapId) {
    const element = document.getElementById(mapId);
    if (!element || !window.L) return null;

    let instance = maps[mapId];
    if (instance && instance.map.getContainer() !== element) {
        instance.map.remove();
        instance = null;
    }
    if (!instance) {
        const map = L.map(element);
        L.tileLayer('https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png', {
            attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a>',
            maxZoom: 19
        }).addTo(map);
        instance = maps[mapId] = { map, layer: L.layerGroup().addTo(map), fresh: true };
    }
    instance.layer.clearLayers();
    return instance;
}

const text = value => Object.assign(document.createElement('span'), { textContent: value });

// Pins that would hide one another are moved apart on screen, and a thin line runs back to the true place.
function spread(map, pins) {
    const zoom = map.getZoom();
    const points = pins.map(p => map.project([p.lat, p.lng], zoom));
    if (pins.length <= 30) {
        for (let pass = 0; pass < 80; pass++) {
            let moved = false;
            for (let i = 0; i < points.length; i++) {
                for (let j = i + 1; j < points.length; j++) {
                    const need = (pins[i].size + pins[j].size) / 2;
                    let dx = points[j].x - points[i].x, dy = points[j].y - points[i].y;
                    let far = Math.hypot(dx, dy);
                    if (far >= need - 0.5) continue;
                    if (far < 0.01) { dx = Math.cos(j * 2.4); dy = Math.sin(j * 2.4); far = 1; }
                    const push = (need - Math.min(far, need)) / 2;
                    const step = L.point(dx / far * push, dy / far * push);
                    points[i] = points[i].subtract(step);
                    points[j] = points[j].add(step);
                    moved = true;
                }
            }
            if (!moved) break;
        }
    }
    return points.map(p => map.unproject(p, zoom));
}

function drawRiver(instance) {
    const map = instance.map;
    const { towers, families, arrows, page } = instance.river;
    instance.layer.clearLayers();
    // A pin with a word under it takes more room.
    const near = map.getZoom() >= closeUp;
    const pins = families.map(f => ({ lat: f.lat, lng: f.lng, size: f.sounds ? 52 : 42, family: f }))
        .concat(towers.filter(t => t.tag || near || t.symbol === '!').map(t => ({ lat: t.lat, lng: t.lng, size: t.kind === 'follow-wet' || t.symbol === '!' ? 52 : t.tag ? 42 : 20, tower: t })));
    const places = spread(map, pins);
    const at = {};
    pins.forEach((pin, i) => {
        at[(pin.family ?? pin.tower).id] = places[i];
        if (map.project(places[i]).distanceTo(map.project([pin.lat, pin.lng])) > 6) {
            L.polyline([[pin.lat, pin.lng], places[i]], { color: '#8a8f98', weight: 1, interactive: false }).addTo(instance.layer);
        }
    });
    for (const arrow of arrows) {
        const from = at[arrow.tower] ?? L.latLng(arrow.from), to = at[arrow.family] ?? L.latLng(arrow.to);
        const color = arrow.warn ? '#e0352b' : '#3d7bd9';
        L.polyline([from, to], { color, weight: 3, dashArray: arrow.dashed ? '8 7' : null }).addTo(instance.layer);
        // The head sits near the family end, turned along the line.
        const a = map.project(from), b = map.project(to);
        const angle = Math.atan2(b.y - a.y, b.x - a.x) * 180 / Math.PI;
        const head = map.unproject(a.add(b.subtract(a).multiplyBy(0.62)));
        L.marker(head, {
            icon: L.divIcon({ className: 'arrow-head', html: `<span style="color: ${color}; transform: rotate(${angle}deg)">➤</span>`, iconSize: [22, 22], iconAnchor: [11, 11] }),
            interactive: false
        }).addTo(instance.layer);
    }
    for (const pin of pins) {
        const family = pin.family, tower = pin.tower;
        const item = family ?? tower;
        const word = family ? (family.sounds ? 'SOUNDS' : '') : tower.kind === 'follow-wet' ? 'WET' : tower.symbol === '!' ? 'CHECK' : '';
        const kind = family ? `map-family ${family.sounds ? 'sounds' : ''}` : tower.tag ? tower.kind : 'map-other';
        const name = family ? `${family.tag}: ${family.label}` : tower.tag ? `${tower.tag}: ${tower.label}` : tower.label;
        const html = `<span class="shape"><span>${family ? family.tag : tower.tag ?? ''}</span></span>`
            + (word ? `<span class="pin-word">${word}</span>` : '');
        const marker = L.marker(at[item.id], {
            icon: L.divIcon({ className: `device-marker ${kind}`, html, iconSize: [40, 40], iconAnchor: [20, 20] }),
            title: name,
            alt: name,
            zIndexOffset: word ? 2000 : pin.size > 20 ? 1000 : 0
        }).bindTooltip(text(family ? family.label : tower.caption), { direction: 'top', offset: [0, -16] })
            .addTo(instance.layer);
        if (page) marker.on('click', () => page.invokeMethodAsync(family ? 'PickFamily' : 'PickTower', item.id));
    }
    // The family's name beside its square, where there is room; the key below has every one.
    instance.names ??= L.layerGroup().addTo(map);
    const names = families.map(f => ({
        name: f.label.replace(/^SOUNDS: /, ''), lat: at[f.id].lat, lng: at[f.id].lng,
        kind: f.sounds ? 'warned' : '', word: '', weight: f.sounds ? 2 : 1
    }));
    setTimeout(() => placeLabels(map, instance.names, names), 0);
}

// Towers, families and arrows from a tower to the family it sets off. The pins carry a number or a letter;
// the key under the map says in words what each one is.
export function showRiver(mapId, towers, families, arrows, page, fit) {
    const instance = open(mapId);
    if (!instance) return;
    const map = instance.map;
    instance.river = { towers, families, arrows, page };
    const points = towers.map(t => [t.lat, t.lng]).concat(families.map(f => [f.lat, f.lng]));
    if ((fit || instance.fresh) && points.length) {
        // Room around the edge for the zoom buttons and for pins moved apart.
        map.zoomControl.setPosition('bottomleft');
        map.fitBounds(L.latLngBounds(points), { maxZoom: 14, paddingTopLeft: [56, 40], paddingBottomRight: [40, 56] });
        instance.fresh = false;
    }
    if (!instance.zooming) {
        instance.zooming = true;
        map.on('zoomend', () => drawRiver(instance));
        map.on('moveend', () => drawRiver(instance));
    }
    drawRiver(instance);
    drawWater(map);
}

export function show(mapId, markers, page, fit, home) {
    const instance = open(mapId);
    if (!instance) return;
    drawWater(instance.map);
    fit = fit || instance.fresh;
    instance.fresh = false;
    if (home) {
        for (const tower of markers.filter(m => m.chosen)) {
            L.polyline([[tower.lat, tower.lng], [home.lat, home.lng]], { color: '#0b5f8a', weight: 2.5, dashArray: '6 6' })
                .addTo(instance.layer);
        }
        L.circleMarker([home.lat, home.lng], { radius: 9, color: '#06243d', fillOpacity: 0.9 })
            .bindTooltip(Object.assign(document.createElement('span'), { textContent: `Your family: ${home.name}` }), { permanent: true, direction: 'bottom' })
            .addTo(instance.layer);
    }
    for (const tower of markers) {
        const symbol = tower.chosen ? '✓' : tower.open ? '+' : '×';
        const kind = tower.chosen ? 'follow-chosen' : tower.open ? 'follow-open' : 'follow-closed';
        const label = `${tower.name}, ${tower.note}`;
        const marker = L.marker([tower.lat, tower.lng], {
            icon: L.divIcon({
                className: `device-marker ${kind}`,
                html: `<span class="shape"><span>${symbol}</span></span>`,
                iconSize: [48, 48],
                iconAnchor: [24, 24]
            }),
            title: label,
            alt: label,
            zIndexOffset: tower.chosen ? 1000 : 0
        });
        if (tower.open) marker.on('click', () => page.invokeMethodAsync('Toggle', tower.id));
        if (markers.length <= 30) {
            const text = document.createElement('span');
            text.textContent = `${symbol} ${tower.name}`;
            marker.bindTooltip(text, { permanent: tower.chosen, direction: 'top', offset: [0, -20] });
        }
        marker.addTo(instance.layer);
    }

    if (fit && markers.length) {
        const points = markers.map(m => [m.lat, m.lng]).concat(home ? [[home.lat, home.lng]] : []);
        instance.map.fitBounds(L.latLngBounds(points).pad(0.1), { maxZoom: 14 });
    }
}

export function destroy(mapId) {
    if (maps[mapId]) {
        maps[mapId].map.remove();
        delete maps[mapId];
    }
}
