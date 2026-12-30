// The map half of the follow-list picker. A marker says by its symbol, not only its colour, whether the tower
// is chosen (✓), can be chosen (+) or cannot (×). Tapping one that can be chosen toggles it.
const maps = {};

export function show(mapId, markers, page, fit) {
    const element = document.getElementById(mapId);
    if (!element || !window.L) return;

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
        instance = maps[mapId] = { map, layer: L.layerGroup().addTo(map) };
        fit = true;
    }

    instance.layer.clearLayers();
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
        marker.addTo(instance.layer);
    }

    if (fit && markers.length) {
        instance.map.fitBounds(L.latLngBounds(markers.map(m => [m.lat, m.lng])).pad(0.1), { maxZoom: 14 });
    }
}

export function destroy(mapId) {
    if (maps[mapId]) {
        maps[mapId].map.remove();
        delete maps[mapId];
    }
}
