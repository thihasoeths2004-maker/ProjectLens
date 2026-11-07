// All handlers belong to the popup node and are collected with it on navigation.
export function prepare(id, trigger) {
    const popup = document.getElementById(id);
    if (!popup?.classList.contains('dashboard-month-popup') || !trigger?.isConnected) return;
    popup.onkeydown = event => {
        const current = event.target.closest('button[data-review-month]');
        if (!current || event.altKey || event.ctrlKey || event.metaKey) return;
        const buttons = [...popup.querySelectorAll('button[data-review-month]')];
        const step = { ArrowLeft: -1, ArrowRight: 1, ArrowUp: -3, ArrowDown: 3 }[event.key];
        let target;
        if (event.key === 'Home') target = buttons.find(button => !button.disabled);
        else if (event.key === 'End') target = buttons.findLast(button => !button.disabled);
        else if (step) {
            for (let i = buttons.indexOf(current) + step; i >= 0 && i < buttons.length; i += step) {
                if (!buttons[i].disabled) { target = buttons[i]; break; }
            }
        } else return; // Preserve Tab, Enter, Space and Radzen's Escape handling.
        event.preventDefault();
        target?.focus({ preventScroll: true });
    };

    popup.__reviewMonthObserver?.disconnect();
    let wasOpen = false;
    const synchronize = () => {
        const open = popup.classList.contains('rz-open') && !popup.classList.contains('rz-close') && popup.style.display !== 'none';
        if (!open) {
            // Make the exit immediately noninteractive. Radzen's delayed focus
            // restoration must not refocus a month button during the close animation.
            if (popup.contains(document.activeElement) && trigger?.isConnected && !trigger.disabled) {
                trigger.focus({ preventScroll: true });
            }
            popup.inert = true;
            popup.removeAttribute('data-review-month-positioned');
        } else {
            popup.inert = false;
            // Lazy Radzen panels may be portaled after measuring their anchor.
            // Align to the trigger and clamp to the visible viewport before paint.
            const viewport = window.visualViewport;
            const left = (viewport?.offsetLeft ?? 0) + 12;
            const top = (viewport?.offsetTop ?? 0) + 12;
            const right = left + (viewport?.width ?? document.documentElement.clientWidth) - 24;
            const bottom = top + (viewport?.height ?? document.documentElement.clientHeight) - 24;
            const setStyle = (property, value) => { if (popup.style[property] !== value) popup.style[property] = value; };
            setStyle('position', 'fixed');
            setStyle('maxWidth', `${right - left}px`);
            setStyle('maxHeight', `${bottom - top}px`);
            const bounds = trigger.getBoundingClientRect();
            const width = popup.offsetWidth, height = popup.offsetHeight;
            const below = bottom - bounds.bottom - 8, above = bounds.top - top - 8;
            const preferredTop = below >= height || below >= above ? bounds.bottom + 8 : bounds.top - height - 8;
            setStyle('left', `${Math.max(left, Math.min(bounds.right - width, right - width))}px`);
            setStyle('top', `${Math.max(top, Math.min(preferredTop, bottom - height))}px`);
            popup.setAttribute('data-review-month-positioned', 'true');
            if (!wasOpen) {
                const target = popup.querySelector('button[data-review-month][aria-pressed="true"]:not(:disabled)') ??
                    popup.querySelector('button[data-review-month]:not(:disabled)');
                target?.focus({ preventScroll: true });
            }
        }
        wasOpen = open;
    };
    const observer = new MutationObserver(synchronize);
    popup.__reviewMonthObserver = observer;
    observer.observe(popup, { attributes: true, attributeFilter: ['class', 'style'] });
    synchronize();
}
