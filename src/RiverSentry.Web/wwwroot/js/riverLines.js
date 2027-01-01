// The Guadalupe and its creeks, drawn under the markers from a small file kept with the site
// (data/river.json, from OpenStreetMap), so that the river is there even when the map tiles are not.
let data;

const load = () => data ??= fetch('data/river.json').then(r => r.ok ? r.json() : Promise.reject(r.status))
    .catch(e => { data = undefined; throw e; });

export async function drawRiver(map) {
    if (map.rsRiver) return;
    map.rsRiver = true;
    let file;
    try { file = await load(); } catch { map.rsRiver = false; return; }
    if (!map.getContainer().isConnected) return;

    const pane = map.createPane('rsRiver');
    pane.style.zIndex = 350;
    pane.style.pointerEvents = 'none';
    const renderer = L.svg({ pane: 'rsRiver', padding: 0.5 });
    const names = [];
    // Casings first, so that a creek joins the river without a line across it.
    for (const part of ['casing', 'water']) {
        for (const water of file.waters) {
            L.polyline(water.lines, { renderer, interactive: false, className: `rv-${part} rv-${water.kind}` }).addTo(map);
        }
    }
    for (const water of file.waters) {
        const longest = water.lines.reduce((a, b) => b.length > a.length ? b : a);
        names.push({ kind: water.kind, name: water.name, at: longest[Math.floor(longest.length / 2)] });
    }
    const labels = L.layerGroup().addTo(map);
    const shown = () => {
        labels.clearLayers();
        for (const n of names) {
            if (n.kind === 'creek' && map.getZoom() < 12) continue;
            L.marker(n.at, {
                pane: 'rsRiver', interactive: false, keyboard: false,
                icon: L.divIcon({ className: 'rv-water-name', html: `<span>${n.name}</span>`, iconSize: [0, 0] })
            }).addTo(labels);
        }
    };
    map.on('zoomend', shown);
    if (map._loaded) shown(); else map.once('load', shown);
    map.attributionControl?.addAttribution('River lines &copy; OpenStreetMap contributors (ODbL)');
}

// Names are put where they cover nothing already there, most important first; one that fits nowhere is left out.
export function placeLabels(map, layer, labels) {
    layer.clearLayers();
    if (!map._loaded) return;
    const taken = [];
    const box = map.getContainer().getBoundingClientRect();
    // Pins, the map's own buttons and credits, and what the page lays over the map.
    const covering = [...map.getContainer().querySelectorAll('.leaflet-marker-icon:not(.rv-label):not(.rv-water-name), .leaflet-marker-icon .chip-word, .leaflet-control'),
        ...(map.getContainer().closest('.rv-main')?.querySelectorAll('.rv-counts .counts, .rv-note, .rv-alarms > *') ?? [])];
    for (const marker of covering) {
        const r = marker.getBoundingClientRect();
        taken.push([r.left - box.left, r.top - box.top, r.right - box.left, r.bottom - box.top]);
    }
    const hits = b => taken.some(t => b[0] < t[2] && b[2] > t[0] && b[1] < t[3] && b[3] > t[1]);
    const probe = document.createElement('div');
    probe.className = 'rv-label';
    probe.style.visibility = 'hidden';
    map.getContainer().appendChild(probe);
    const size = map.getSize();
    for (const label of [...labels].sort((a, b) => b.weight - a.weight)) {
        const content = document.createElement('span');
        content.className = `rv-name ${label.kind}`;
        content.appendChild(Object.assign(document.createElement('b'), { textContent: label.name }));
        if (label.word) content.appendChild(Object.assign(document.createElement('small'), { textContent: label.word }));
        probe.replaceChildren(content);
        const w = content.offsetWidth, h = content.offsetHeight;
        const p = map.latLngToContainerPoint([label.lat, label.lng]);
        if (p.x < 0 || p.y < 0 || p.x > size.x || p.y > size.y) continue;
        const places = [[-w / 2, -h - 30], [-w / 2, 30], [34, -h / 2], [-w - 34, -h / 2], [26, -h - 20], [-w - 26, 20], [26, 20], [-w - 26, -h - 20]];
        const place = places.find(([x, y]) => {
            const b = [p.x + x, p.y + y, p.x + x + w, p.y + y + h];
            return b[0] > 2 && b[1] > 2 && b[2] < size.x - 2 && b[3] < size.y - 2 && !hits(b);
        });
        if (!place) continue;
        taken.push([p.x + place[0], p.y + place[1], p.x + place[0] + w, p.y + place[1] + h]);
        L.marker([label.lat, label.lng], {
            interactive: false, keyboard: false, zIndexOffset: -500,
            icon: L.divIcon({ className: 'rv-label', html: content.outerHTML, iconSize: [w, h], iconAnchor: [-place[0], -place[1]] })
        }).addTo(layer);
    }
    probe.remove();
}
