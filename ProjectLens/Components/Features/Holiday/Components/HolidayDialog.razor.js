const dialogs = new WeakMap();
export function open(element, reference) {
    const state = { busy: false, focus: document.activeElement };
    state.cancel = event => {
        event.preventDefault();
        if (!state.busy) reference.invokeMethodAsync("Close");
    };
    dialogs.set(element, state);
    element.addEventListener("cancel", state.cancel);
    element.showModal();
    element.querySelector("[autofocus]")?.focus();
    // Radzen portals calendars to body; a modal dialog makes those nodes inert.
    // Keep only this dialog's calendar in its top layer and within its bounds.
    state.popupObserver = new MutationObserver(() => {
        for (const popup of document.querySelectorAll("body > .rz-datepicker-popup-container.rz-open, body > .rz-dropdown-panel.rz-open")) {
            const owner = [...element.querySelectorAll(".rz-datepicker[id], .holiday-calendar-popup [role='combobox'][id]")]
                .find(control => popup.id === `popup${control.id}` || popup.id === `popup-${control.id}`);
            if (!owner) continue;
            const host = owner.closest(".holiday-calendar-popup") || element;
            const popupRect = popup.getBoundingClientRect();
            const dialogRect = host.getBoundingClientRect();
            const inset = 12;
            const left = Math.max(inset, Math.min(popupRect.left - dialogRect.left - host.clientLeft,
                host.clientWidth - popupRect.width - inset));
            const top = Math.max(inset, Math.min(popupRect.top - dialogRect.top - host.clientTop,
                host.clientHeight - popupRect.height - inset));
            host.appendChild(popup);
            popup.classList.add("holiday-calendar-popup");
            popup.style.position = "absolute";
            popup.style.left = `${left + host.scrollLeft}px`;
            popup.style.top = `${top + host.scrollTop}px`;
            popup.style.maxWidth = `${host.clientWidth - inset * 2}px`;
            popup.style.maxHeight = `${host.clientHeight - inset * 2}px`;
            popup.style.overflow = "auto";
        }
    });
    state.popupObserver.observe(document.body, { childList: true, subtree: true, attributes: true, attributeFilter: ["class"] });
}
export function setBusy(element, busy) { const state = dialogs.get(element); if (state) state.busy = busy; }
export function dispose(element) {
    const state = dialogs.get(element);
    if (!state) return;
    state.popupObserver?.disconnect();
    element.removeEventListener("cancel", state.cancel);
    if (element.open) element.close();
    if (state.focus?.isConnected) state.focus.focus();
    dialogs.delete(element);
}
