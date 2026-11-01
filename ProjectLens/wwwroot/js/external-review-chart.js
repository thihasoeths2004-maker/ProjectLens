// Coalesce width changes in the browser; Radzen still owns chart measurement, rendering and interaction.
export function observe(viewport, surface) {
    const view = viewport.ownerDocument.defaultView;
    if (!view.ResizeObserver) return { dispose() {} };

    let timer = 0;
    let width = 0;
    let disposed = false;

    function commit() {
        timer = 0;
        if (disposed || !viewport.isConnected) return;
        const next = Math.round(viewport.getBoundingClientRect().width);
        if (next > 0 && next !== width) {
            width = next;
            surface.style.width = `${next}px`;
        }
    }

    function dispose() {
        if (disposed) return;
        disposed = true;
        view.clearTimeout(timer);
        observer.disconnect();
        surface.style.removeProperty("width");
    }

    const observer = new view.ResizeObserver(() => {
        if (disposed) return;
        if (!viewport.isConnected) { dispose(); return; }
        view.clearTimeout(timer);
        timer = 0;
        const next = Math.round(viewport.getBoundingClientRect().width);
        if (next > 0 && next !== width) timer = view.setTimeout(commit, 150);
    });

    commit();
    observer.observe(viewport);
    return { dispose };
}
