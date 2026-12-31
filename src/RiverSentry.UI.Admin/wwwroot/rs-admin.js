// MudBlazor's script and styles are fetched only when a data page is opened, from this site.
const loading = new Map();

function once(key, make) {
    if (!loading.has(key)) {
        loading.set(key, new Promise((resolve, reject) => {
            const element = make();
            element.onload = () => resolve();
            element.onerror = () => { loading.delete(key); element.remove(); reject(new Error('Could not load ' + key)); };
            document.head.appendChild(element);
        }));
    }
    return loading.get(key);
}

const style = href => once(href, () => Object.assign(document.createElement('link'), { rel: 'stylesheet', href }));
const script = src => once(src, () => Object.assign(document.createElement('script'), { src }));

export async function load(styles, scripts) {
    for (const href of styles) await style(href);
    for (const src of scripts) await script(src);
}
