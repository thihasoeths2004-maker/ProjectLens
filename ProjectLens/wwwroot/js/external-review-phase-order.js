// Drag stays local; only the final ID/position reaches Blazor. Arrow buttons also work without this module.
export function observe(zone, receiver, options = {}) {
    const attribute = options.attribute || "data-phase-id", selector = `[${attribute}]`, handle = options.handle || ".er-phase-reorder-handle", method = options.method || "ReorderPhase";
    const viewport = (options.viewport ? zone.querySelector(options.viewport) : null) || zone;
    const view = zone.ownerDocument.defaultView;
    let drag = null, frame = 0, pending = false, disposed = false;
    const rows = () => Array.from(zone.querySelectorAll(selector));
    const unavailable = () => disposed || pending || zone.getAttribute('aria-disabled') === 'true';
    function clearMarks() {
        zone.querySelectorAll('.is-drop-before,.is-drop-after,.is-dragging')
            .forEach(row => row.classList.remove('is-drop-before', 'is-drop-after', 'is-dragging'));
    }
    function updateTarget() {
        clearMarks(); drag.target = null;
        drag.row.classList.add('is-dragging');
        const box = viewport.getBoundingClientRect();
        if (drag.x < box.left || drag.x > box.right || drag.y < box.top || drag.y > box.bottom) return;
        const list = rows();
        const target = list.find(row => drag.y <= row.getBoundingClientRect().bottom) || list.at(-1);
        if (!target || target === drag.row) return;
        drag.target = target;
        const rect = target.getBoundingClientRect(); drag.after = drag.y > rect.top + rect.height / 2;
        target.classList.add(drag.after ? 'is-drop-after' : 'is-drop-before');
    }
    function scroll() {
        frame = 0;
        if (!drag?.active || disposed) return;
        const box = viewport.getBoundingClientRect(), before = viewport.scrollTop;
        if (drag.x >= box.left && drag.x <= box.right) {
            if (drag.y < box.top + 28) viewport.scrollTop -= 8;
            else if (drag.y > box.bottom - 28) viewport.scrollTop += 8;
        }
        if (viewport.scrollTop !== before) updateTarget();
        frame = view.requestAnimationFrame(scroll);
    }
    async function commit(id, destination) {
        if (unavailable()) return;
        pending = true;
        try { await receiver.invokeMethodAsync(method, id, destination); }
        catch (error) { if (!disposed && zone.isConnected) console.warn('Phase reorder unavailable; use the arrow controls after reconnecting.', error); }
        finally { pending = false; }
    }
    function start(event) {
        const grip = event.target.closest(handle);
        if (!grip || grip.disabled || event.button !== 0 || unavailable() || drag) return;
        const row = grip.closest(selector);
        drag = { grip, row, id: Number(row.getAttribute(attribute)), pointer: event.pointerId,
            startX: event.clientX, startY: event.clientY, x: event.clientX, y: event.clientY, active: false, target: null };
        grip.focus({ preventScroll: true }); grip.setPointerCapture(event.pointerId); event.preventDefault();
    }
    function move(event) {
        if (!drag || drag.pointer !== event.pointerId) return;
        drag.x = event.clientX; drag.y = event.clientY;
        if (!drag.active && Math.hypot(drag.x - drag.startX, drag.y - drag.startY) < 5) return;
        if (!drag.active) { drag.active = true; frame = view.requestAnimationFrame(scroll); }
        event.preventDefault(); updateTarget();
    }
    function finish(event, cancel = false) {
        if (!drag || (event && drag.pointer !== event.pointerId)) return;
        const current = drag; drag = null; view.cancelAnimationFrame(frame); frame = 0; clearMarks();
        if (current.grip.hasPointerCapture(current.pointer)) current.grip.releasePointerCapture(current.pointer);
        if (cancel || !current.active || !current.target) return;
        const list = rows().filter(row => row !== current.row);
        void commit(current.id, list.indexOf(current.target) + (current.after ? 1 : 0));
    }
    const drop = event => finish(event);
    const cancel = event => finish(event, true);
    function key(event) {
        if (drag?.active && event.key === 'Escape') { event.preventDefault(); event.stopPropagation(); finish(null, true); return; }
        const grip = event.target.closest(handle);
        if (!grip || !event.altKey || !['ArrowUp', 'ArrowDown'].includes(event.key) || unavailable()) return;
        event.preventDefault();
        const row = grip.closest(selector), list = rows(), destination = list.indexOf(row) + (event.key === 'ArrowUp' ? -1 : 1);
        if (destination >= 0 && destination < list.length) void commit(Number(row.getAttribute(attribute)), destination);
    }
    zone.addEventListener('pointerdown', start); zone.addEventListener('pointermove', move);
    zone.addEventListener('pointerup', drop); zone.addEventListener('pointercancel', cancel);
    zone.addEventListener('lostpointercapture', cancel); zone.addEventListener('keydown', key);
    return { dispose() {
        disposed = true; finish(null, true);
        zone.removeEventListener('pointerdown', start); zone.removeEventListener('pointermove', move);
        zone.removeEventListener('pointerup', drop); zone.removeEventListener('pointercancel', cancel);
        zone.removeEventListener('lostpointercapture', cancel); zone.removeEventListener('keydown', key);
    } };
}
