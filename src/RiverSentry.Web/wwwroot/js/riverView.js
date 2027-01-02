// The map of the overview: the river, the towers (grouped by deviceMap.js), family names, and the replay of a flood.
import { showMarkers, getMap, destroyMap } from '/_content/RiverSentry.UI.Shared/js/deviceMap.js';
import { drawRiver, placeLabels } from './riverLines.js';

const views = {};

function view(mapId, map) {
    let v = views[mapId];
    if (v && v.map === map) return v;
    v = views[mapId] = { map, labels: L.layerGroup(), dots: L.layerGroup(), names: [], replaying: false };
    v.labels.addTo(map);
    v.dots.addTo(map);
    v.renderer = L.canvas({ padding: 0.5 });
    map.zoomControl?.setPosition('bottomright');
    // After deviceMap.js has regrouped its pins.
    const place = () => setTimeout(() => placeLabels(map, v.labels, v.names), 0);
    map.on('zoomend moveend', place);
    v.place = place;
    v.resize = new ResizeObserver(() => { map.invalidateSize(); place(); });
    v.resize.observe(map.getContainer());
    return v;
}

// The room to leave clear when the map fits itself: what is laid over it, measured, so that the river is not
// behind the alarm panel.
function clearOf(mapId) {
    const element = document.getElementById(mapId);
    const over = element?.closest('.rv-main')?.querySelector('.rv-over');
    const box = element?.getBoundingClientRect();
    // Room for the view buttons, which lie over the top of the map.
    let top = 120, left = 48;
    if (box && over && getComputedStyle(over).position === 'absolute') {
        const counts = over.querySelector('.rv-counts')?.getBoundingClientRect();
        if (counts) top = Math.max(top, counts.bottom - box.top + 24);
        const alarms = over.querySelector('.rv-alarms')?.getBoundingClientRect();
        if (alarms?.height) left = Math.max(left, alarms.right - box.left + 80);
    }
    return { tl: [Math.min(left, (box?.width ?? 900) * 0.5), Math.min(top, (box?.height ?? 600) * 0.4)], br: [Math.min(80, (box?.width ?? 900) * 0.12), 56] };
}

// replay: null for the live map, else the towers as they had been warned by a moment of the past.
export function show(mapId, markers, names, replay, fit, refocus) {
    const padding = clearOf(mapId);
    showMarkers(mapId, replay ? [] : markers, fit, padding, refocus);
    const map = getMap(mapId);
    if (!map) return;
    const v = view(mapId, map);
    v.names = names;
    v.dots.clearLayers();
    if (replay) {
        const style = getComputedStyle(map.getContainer());
        const color = name => style.getPropertyValue(name).trim();
        const warned = color(replay.simulated ? '--drill' : '--alarm-fill') || '#c4161c';
        for (const tower of replay.towers) {
            // Warned is a filled dot with a white edge; not yet warned is a hollow one: not by colour alone.
            L.circleMarker([tower.lat, tower.lng], {
                renderer: v.renderer, interactive: false,
                radius: tower.warned ? 7 : 3.5, weight: tower.warned ? 2 : 1.5,
                color: tower.warned ? '#fff' : '#57606a', fillColor: tower.warned ? warned : '#fff', fillOpacity: tower.warned ? 1 : 0.85
            }).addTo(v.dots);
        }
        if (!v.replaying && replay.towers.length) {
            const mine = replay.towers.filter(t => t.inEvent);
            map.fitBounds(L.latLngBounds((mine.length ? mine : replay.towers).map(t => [t.lat, t.lng])), {
                paddingTopLeft: padding.tl, paddingBottomRight: padding.br, maxZoom: 13, animate: false
            });
        }
    } else if (!map._loaded && !markers.length) {
        map.setView([29.95, -98.75], 10);
    }
    v.replaying = !!replay;
    drawRiver(map);
    v.place();
}

export function destroy(mapId) {
    views[mapId]?.resize.disconnect();
    delete views[mapId];
    destroyMap(mapId);
}
