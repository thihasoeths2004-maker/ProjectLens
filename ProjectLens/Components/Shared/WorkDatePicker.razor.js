const pickers = new WeakMap();

export function position(anchor, popup) {
    if (!anchor?.isConnected || !popup?.isConnected) return;
    const edge = 12, gap = 7;
    const viewport = window.visualViewport;
    const width = viewport?.width ?? window.innerWidth;
    const height = viewport?.height ?? window.innerHeight;
    const offsetX = viewport?.offsetLeft ?? 0, offsetY = viewport?.offsetTop ?? 0;
    const rect = anchor.getBoundingClientRect();
    popup.style.maxHeight = `${Math.max(160, height - edge * 2)}px`;
    const size = popup.getBoundingClientRect();
    const below = offsetY + height - rect.bottom - gap;
    const above = rect.top - offsetY - gap;
    let top = below >= size.height || below >= above ? rect.bottom + gap : rect.top - gap - size.height;
    top = Math.max(offsetY + edge, Math.min(top, offsetY + height - size.height - edge));
    popup.style.left = `${Math.max(offsetX + edge, Math.min(rect.left, offsetX + width - size.width - edge))}px`;
    popup.style.top = `${top}px`;
}

export function focusDay(popup, date) {
    const target = [...popup.querySelectorAll("[data-date]")].find(button => button.dataset.date === date);
    target?.focus({ preventScroll: true });
}

export function close(popup, restoreFocus = false) {
    const state = pickers.get(popup);
    if (typeof popup?.hidePopover === "function") {
        if (popup.matches(":popover-open")) popup.hidePopover();
    } else if (popup) {
        popup.hidden = true;
        state?.closed();
    }
    if (restoreFocus && state?.anchor.isConnected) state.anchor.focus({ preventScroll: true });
}

export function open(anchor, popup, dotnet, date) {
    if (!anchor?.isConnected || !popup?.isConnected || anchor.matches(":disabled")) return false;
    detach(popup);
    let frame = 0, live = true;
    const notify = (method, ...args) => {
        if (live) dotnet.invokeMethodAsync(method, ...args).catch(() => {});
    };
    const update = () => {
        if (frame) return;
        frame = requestAnimationFrame(() => { frame = 0; if (live) position(anchor, popup); });
    };
    const keydown = event => {
        if (event.key === "Escape") { event.preventDefault(); event.stopPropagation(); close(popup, true); return; }
        const day = event.target.closest("[data-date]");
        if (!day || !popup.contains(day) || anchor.matches(":disabled")) return;
        if (["ArrowLeft", "ArrowRight", "ArrowUp", "ArrowDown", "Home", "End", "PageUp", "PageDown"].includes(event.key)) {
            event.preventDefault(); event.stopPropagation(); notify("MoveFocus", day.dataset.date, event.key);
        }
    };
    const outside = event => {
        if (!popup.contains(event.target) && !anchor.contains(event.target)) close(popup);
    };
    const cleanup = () => {
        live = false;
        if (frame) cancelAnimationFrame(frame);
        window.removeEventListener("resize", update);
        window.removeEventListener("scroll", update, true);
        window.visualViewport?.removeEventListener("resize", update);
        window.visualViewport?.removeEventListener("scroll", update);
        popup.removeEventListener("keydown", keydown);
        popup.removeEventListener("toggle", toggle);
        document.removeEventListener("focusin", outside);
        document.removeEventListener("pointerdown", outside);
        pickers.delete(popup);
    };
    const closed = () => { if (live) { notify("PopoverClosed"); cleanup(); } };
    const toggle = event => { if (event.newState === "closed") closed(); };
    pickers.set(popup, { anchor, cleanup, closed });
    popup.hidden = false;
    if (typeof popup.showPopover === "function") popup.showPopover();
    popup.addEventListener("toggle", toggle);
    popup.addEventListener("keydown", keydown);
    document.addEventListener("focusin", outside);
    document.addEventListener("pointerdown", outside);
    window.addEventListener("resize", update);
    window.addEventListener("scroll", update, true);
    window.visualViewport?.addEventListener("resize", update);
    window.visualViewport?.addEventListener("scroll", update);
    position(anchor, popup);
    focusDay(popup, date);
    return true;
}

export function detach(popup) {
    const state = pickers.get(popup);
    state?.cleanup();
    if (typeof popup?.hidePopover === "function" && popup.matches(":popover-open")) popup.hidePopover();
}
