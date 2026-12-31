// The notification panel as a dialog: focus moves in, Tab stays in, Escape closes, focus goes back to the bell.
let opened = null;

export function open(panel, bell) {
    close();
    const onKey = e => {
        if (e.key === 'Escape') {
            e.preventDefault();
            panel.querySelector('.cardhead button')?.click();
        } else if (e.key === 'Tab') {
            const all = [...panel.querySelectorAll('a[href], button:not([disabled]), select, summary')]
                .filter(el => el.checkVisibility());
            if (all.length === 0) return;
            const first = all[0];
            const last = all[all.length - 1];
            const inside = panel.contains(document.activeElement) && document.activeElement !== panel;
            if (e.shiftKey && (!inside || document.activeElement === first)) {
                e.preventDefault();
                last.focus();
            } else if (!e.shiftKey && (!inside || document.activeElement === last)) {
                e.preventDefault();
                first.focus();
            }
        }
    };
    document.addEventListener('keydown', onKey);
    document.body.classList.add('notify-open');
    panel.focus();
    opened = { onKey, bell };
}

export function close() {
    if (!opened) return;
    document.removeEventListener('keydown', opened.onKey);
    document.body.classList.remove('notify-open');
    if (opened.bell?.isConnected) opened.bell.focus();
    opened = null;
}
