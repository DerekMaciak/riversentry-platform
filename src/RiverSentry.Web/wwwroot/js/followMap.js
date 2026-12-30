// The map half of the follow-list picker. A marker says by its symbol, not only its colour, whether the tower
// is chosen (✓), can be chosen (+) or cannot (×). Tapping one that can be chosen toggles it.
const maps = {};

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

// Towers, families and arrows from a tower to the family it sets off. What a pin means is in its words.
export function showRiver(mapId, towers, families, arrows, page, fit) {
    const instance = open(mapId);
    if (!instance) return;
    const map = instance.map;
    const points = towers.map(t => [t.lat, t.lng]).concat(families.map(f => [f.lat, f.lng]));
    if ((fit || instance.fresh) && points.length) {
        map.fitBounds(L.latLngBounds(points).pad(0.15), { maxZoom: 14 });
        instance.fresh = false;
    }
    for (const arrow of arrows) {
        L.polyline([arrow.from, arrow.to], { color: arrow.warn ? '#b3261e' : '#06243d', weight: 3, dashArray: arrow.dashed ? '8 7' : null })
            .addTo(instance.layer);
        // The head sits near the family end, turned along the line.
        const a = map.project(arrow.from), b = map.project(arrow.to);
        const angle = Math.atan2(b.y - a.y, b.x - a.x) * 180 / Math.PI;
        const at = [arrow.from[0] + (arrow.to[0] - arrow.from[0]) * 0.82, arrow.from[1] + (arrow.to[1] - arrow.from[1]) * 0.82];
        L.marker(at, {
            icon: L.divIcon({ className: 'arrow-head', html: `<span style="transform: rotate(${angle}deg)">➤</span>`, iconSize: [22, 22], iconAnchor: [11, 11] }),
            interactive: false
        }).addTo(instance.layer);
    }
    for (const family of families) {
        const marker = L.circleMarker([family.lat, family.lng], { radius: 11, color: family.sounds ? '#b3261e' : '#06243d', fillOpacity: 0.85 })
            .bindTooltip(text(family.label), { permanent: true, direction: 'bottom', interactive: true })
            .addTo(instance.layer);
        if (page) marker.on('click', () => page.invokeMethodAsync('PickFamily', family.id));
    }
    // On a narrow map every name at once covers the pins: keep the wet and trigger towers, tap for the others.
    const roomy = map.getSize().x >= 600 && towers.length <= 30;
    for (const tower of towers) {
        const named = roomy || towers.length <= 6 || tower.caption.startsWith('WET') || tower.caption.startsWith('▲');
        const marker = L.marker([tower.lat, tower.lng], {
            icon: L.divIcon({
                className: `device-marker ${tower.kind}`,
                html: `<span class="shape"><span>${tower.symbol}</span></span>`,
                iconSize: [48, 48],
                iconAnchor: [24, 24]
            }),
            title: tower.label,
            alt: tower.label,
            zIndexOffset: 1000
        }).bindTooltip(text(tower.caption), { permanent: named, direction: 'top', offset: [0, -20] })
            .addTo(instance.layer);
        if (page) marker.on('click', () => page.invokeMethodAsync('PickTower', tower.id));
    }
}

export function show(mapId, markers, page, fit, home) {
    const instance = open(mapId);
    if (!instance) return;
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
