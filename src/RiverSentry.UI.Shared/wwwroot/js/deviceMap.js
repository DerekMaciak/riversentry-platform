// Leaflet map of towers. Each state has its own shape, symbol and border, not only a colour.
const maps = {};

const symbols = { alarm: '!', drill: 'D', armed: '✓', offline: '', unknown: '?' };

// Names are typed by people: never let one become markup.
function escapeHtml(value) {
    return String(value).replace(/[&<>"']/g, c => `&#${c.charCodeAt(0)};`);
}

export function showMarkers(mapId, markers, fit) {
    const element = document.getElementById(mapId);
    if (!element || !window.L) return;

    let instance = maps[mapId];
    if (instance && instance.map.getContainer() !== element) {
        instance.map.remove();
        instance = null;
    }
    if (!instance) {
        const map = L.map(element, { zoomControl: true, attributionControl: true });
        L.tileLayer('https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png', {
            attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a>',
            maxZoom: 19
        }).addTo(map);
        instance = maps[mapId] = { map, layer: L.layerGroup().addTo(map) };
        fit = true;
    }

    instance.layer.clearLayers();
    for (const tower of markers) {
        const kind = tower.css.split(' ')[0];
        const label = `${tower.name}, ${tower.stateWord}${tower.trigger ? `, ${tower.trigger}` : ''}`;
        const marker = L.marker([tower.lat, tower.lng], {
            icon: L.divIcon({
                className: `device-marker marker-${kind}`,
                html: `<span class="shape"><span>${symbols[kind] ?? '?'}</span></span>`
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
            <span><b>${escapeHtml(tower.stateWord)}</b> · ${escapeHtml(tower.age)}</span>`
            + (tower.trigger ? `<span><b>▲ ${escapeHtml(tower.trigger)}</b></span>` : '');
        const open = document.createElement('button');
        open.type = 'button';
        open.className = 'btn';
        open.textContent = 'Open tower';
        open.addEventListener('click', () => window.rsOpenTower(tower.id));
        popup.appendChild(open);
        marker.bindPopup(popup).addTo(instance.layer);
    }

    if (fit && markers.length) {
        instance.map.fitBounds(L.latLngBounds(markers.map(m => [m.lat, m.lng])).pad(0.1), { maxZoom: 14 });
    }
}

export function destroyMap(mapId) {
    if (maps[mapId]) {
        maps[mapId].map.remove();
        delete maps[mapId];
    }
}
