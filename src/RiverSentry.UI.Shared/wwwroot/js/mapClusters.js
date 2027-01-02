// Grouping of nearby tower pins and the choice of the opening view, for the website's maps. No map library needed:
// positions are given by a project(tower) function. The released store app does not use any of this.

// Worst first. A group looks like its worst member, so an alarm is never inside a calmer one.
export const levels = [
    { key: 'alarm', word: 'alarm', chip: 'ALARM', symbol: '!', said: 'in flood alarm' },
    { key: 'drill', word: 'drill', chip: 'DRILL', symbol: 'D', said: 'in a drill, not a real alarm' },
    { key: 'concern', word: 'check', chip: 'CHECK', symbol: '✕', said: 'disabled, disarmed or with a fault' },
    { key: 'unknown', word: 'not known', chip: 'NOT KNOWN', symbol: '?', said: 'offline or state not known' },
    // Nothing is ever heard from these: a group holding one is not drawn as armed.
    { key: 'unmonitored', word: 'not monitored', chip: '', symbol: '–', said: 'armed, not monitored' },
    { key: 'armed', word: 'armed', chip: '', symbol: '✓', said: 'armed' }
];

export function level(tower) {
    const kind = tower.css.split(' ')[0];
    if (kind === 'alarm' || kind === 'drill') return kind === 'alarm' ? 0 : 1;
    if (tower.concern) return 2;
    return kind !== 'armed' ? 3 : tower.unmonitored ? 4 : 5;
}

// Order of drawing and of importance: by level, and a real tower before a made-up one.
export function rank(tower) {
    return level(tower) * 2 + (tower.demo ? 1 : 0);
}

/**
 * Groups towers closer than radius pixels. Each group sits on its most urgent member, so groups are at least
 * radius apart and an alarm group sits on an alarm.
 */
export function cluster(towers, project, radius) {
    const order = towers.map(t => ({ tower: t, at: project(t) }))
        .sort((a, b) => rank(a.tower) - rank(b.tower) || (a.tower.id < b.tower.id ? -1 : 1));
    const cells = new Map();
    const groups = [];
    for (const item of order) {
        const x = Math.floor(item.at.x / radius), y = Math.floor(item.at.y / radius);
        let best = null, nearest = radius * radius;
        for (let i = x - 1; i <= x + 1; i++) {
            for (let j = y - 1; j <= y + 1; j++) {
                for (const group of cells.get(`${i},${j}`) ?? []) {
                    const d = (group.at.x - item.at.x) ** 2 + (group.at.y - item.at.y) ** 2;
                    if (d < nearest) { nearest = d; best = group; }
                }
            }
        }
        if (best) {
            best.members.push(item.tower);
            continue;
        }
        const group = { at: item.at, lead: item.tower, members: [item.tower] };
        groups.push(group);
        const key = `${x},${y}`;
        if (!cells.has(key)) cells.set(key, []);
        cells.get(key).push(group);
    }
    return groups;
}

/** How many of the group are at each level, in the order of `levels`. */
export function tally(members) {
    const counts = levels.map(() => 0);
    for (const tower of members) counts[level(tower)]++;
    return counts;
}

export function describe(members) {
    const counts = tally(members);
    const demo = members.filter(t => t.demo).length;
    const parts = levels.map((l, i) => counts[i] ? `${counts[i]} ${l.said}` : null).filter(Boolean);
    return `${members.length} towers: ${parts.join(', ')}`
        + (demo === 0 ? '' : demo === members.length ? '. Demo towers' : `. ${demo} of them demo towers`);
}

/**
 * The towers the map should open on: those in a real alarm; else in a demo alarm; else in a drill; else the
 * largest group of towers that lie within about 30 km of one another.
 */
export function opening(towers) {
    for (const wanted of [t => level(t) === 0 && !t.demo, t => level(t) === 0, t => level(t) === 1]) {
        const found = towers.filter(wanted);
        if (found.length) return found;
    }

    const size = 0.3;
    const cells = new Map();
    for (const tower of towers) {
        const key = `${Math.floor(tower.lat / size)},${Math.floor(tower.lng / size)}`;
        if (!cells.has(key)) cells.set(key, []);
        cells.get(key).push(tower);
    }
    const seen = new Set();
    let largest = [];
    for (const start of cells.keys()) {
        if (seen.has(start)) continue;
        seen.add(start);
        const queue = [start];
        const found = [];
        while (queue.length) {
            const key = queue.pop();
            found.push(...cells.get(key));
            const [x, y] = key.split(',').map(Number);
            for (let i = x - 1; i <= x + 1; i++) {
                for (let j = y - 1; j <= y + 1; j++) {
                    const next = `${i},${j}`;
                    if (cells.has(next) && !seen.has(next)) { seen.add(next); queue.push(next); }
                }
            }
        }
        if (found.length > largest.length) largest = found;
    }
    return largest;
}
