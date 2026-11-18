/* =========================================================
   ProjectPhaseCustomFields.razor.js
   - scroll reveal animations
   - animated stat counters
   - HTML5 drag & drop reordering -> ReorderAsync([ids])
   ========================================================= */

let observer = null;
let cleanups = [];

export function init(root, dotNetRef) {
    dispose();
    if (!root) return;

    setupReveal(root);
    setupCounters(root);
    setupDragDrop(root, dotNetRef);
}

/* ---------- reveal on scroll ---------- */
function setupReveal(root) {
    const items = root.querySelectorAll('.reveal');
    if (!items.length) return;

    if (!('IntersectionObserver' in window)) {
        items.forEach(el => el.classList.add('is-in'));
        return;
    }

    observer = new IntersectionObserver((entries, obs) => {
        entries.forEach(entry => {
            if (entry.isIntersecting) {
                entry.target.classList.add('is-in');
                obs.unobserve(entry.target);
            }
        });
    }, { threshold: 0.08, rootMargin: '0px 0px -40px 0px' });

    items.forEach(el => {
        if (!el.classList.contains('is-in')) observer.observe(el);
    });
}

/* ---------- animated counters ---------- */
function setupCounters(root) {
    root.querySelectorAll('.pcf-stat__value[data-count]').forEach(el => {
        const target = parseInt(el.dataset.count || '0', 10);
        if (el.dataset.animated === String(target)) return;
        el.dataset.animated = String(target);

        if (window.matchMedia('(prefers-reduced-motion: reduce)').matches || target === 0) {
            el.textContent = String(target);
            return;
        }

        const duration = 650;
        const start = performance.now();

        const step = (now) => {
            const p = Math.min((now - start) / duration, 1);
            const eased = 1 - Math.pow(1 - p, 3);
            el.textContent = String(Math.round(target * eased));
            if (p < 1) requestAnimationFrame(step);
        };
        requestAnimationFrame(step);
    });
}

/* ---------- drag & drop reordering ---------- */
function setupDragDrop(root, dotNetRef) {
    const list = root.querySelector('#pcfSortable');
    if (!list) return;

    let dragged = null;
    let dropped = false;

    const cards = Array.from(list.querySelectorAll('.pcf-card'));
    cards.forEach(card => {
        const handle = card.querySelector('.pcf-card__handle');
        if (!handle) return;

        const onHandleDown = () => { if (!root.dataset.orderSaving) card.setAttribute('draggable', 'true'); };
        const onHandleUp = () => { card.removeAttribute('draggable'); };

        const onDragStart = (e) => {
            if (root.dataset.orderSaving) { e.preventDefault(); return; }
            dragged = card;
            dropped = false;
            card.classList.add('pcf-dragging');
            e.dataTransfer.effectAllowed = 'move';
            try { e.dataTransfer.setData('text/plain', card.dataset.id || ''); } catch { /* noop */ }
        };

        const onDragEnd = async () => {
            card.classList.remove('pcf-dragging');
            card.removeAttribute('draggable');
            list.querySelectorAll('.pcf-drop-target').forEach(n => n.classList.remove('pcf-drop-target'));

            const ids = Array.from(list.querySelectorAll('.pcf-card'))
                .map(n => parseInt(n.dataset.id, 10))
                .filter(n => !Number.isNaN(n));

            // Restore Blazor's expected DOM before it renders the committed order.
            // This also restores the original order on a cancelled or failed save.
            cards.forEach(node => list.appendChild(node));
            dragged = null;
            const changed = ids.some((id, index) => id !== Number(cards[index].dataset.id));
            if (dotNetRef && dropped && changed && !root.dataset.orderSaving) {
                root.dataset.orderSaving = 'true';
                try { await dotNetRef.invokeMethodAsync('ReorderAsync', ids); }
                catch { /* The original DOM is already restored; never imply a saved order. */ }
                finally { delete root.dataset.orderSaving; }
            }
        };

        const onDragOver = (e) => {
            if (!dragged) return;
            e.preventDefault();
            e.dataTransfer.dropEffect = 'move';
            // Moving the preview can place the dragged card under the pointer.
            // Keep it a valid drop target without moving it relative to itself.
            if (dragged === card) return;
            card.classList.add('pcf-drop-target');

            const rect = card.getBoundingClientRect();
            const after = (e.clientY - rect.top) > rect.height / 2;
            list.insertBefore(dragged, after ? card.nextSibling : card);
        };

        const onDragLeave = () => card.classList.remove('pcf-drop-target');
        const onDrop = (e) => { e.preventDefault(); dropped = true; card.classList.remove('pcf-drop-target'); };

        handle.addEventListener('mousedown', onHandleDown);
        handle.addEventListener('touchstart', onHandleDown, { passive: true });
        document.addEventListener('mouseup', onHandleUp);

        card.addEventListener('dragstart', onDragStart);
        card.addEventListener('dragend', onDragEnd);
        card.addEventListener('dragover', onDragOver);
        card.addEventListener('dragleave', onDragLeave);
        card.addEventListener('drop', onDrop);

        cleanups.push(() => {
            handle.removeEventListener('mousedown', onHandleDown);
            handle.removeEventListener('touchstart', onHandleDown);
            document.removeEventListener('mouseup', onHandleUp);
            card.removeEventListener('dragstart', onDragStart);
            card.removeEventListener('dragend', onDragEnd);
            card.removeEventListener('dragover', onDragOver);
            card.removeEventListener('dragleave', onDragLeave);
            card.removeEventListener('drop', onDrop);
        });
    });
}

export function dispose() {
    if (observer) { observer.disconnect(); observer = null; }
    cleanups.forEach(fn => { try { fn(); } catch { /* noop */ } });
    cleanups = [];
}
