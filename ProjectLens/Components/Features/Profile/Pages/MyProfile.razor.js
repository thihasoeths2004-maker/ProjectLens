const handlers = new WeakMap();

export function open(dialog) {
    if (!handlers.has(dialog)) {
        const dismissOnBackdrop = event => {
            if (event.target !== dialog) return;
            const bounds = dialog.getBoundingClientRect();
            if (event.clientX < bounds.left || event.clientX > bounds.right ||
                event.clientY < bounds.top || event.clientY > bounds.bottom) dialog.close();
        };
        dialog.addEventListener('click', dismissOnBackdrop);
        handlers.set(dialog, dismissOnBackdrop);
    }
    // Native modal behavior contains keyboard focus, supports Escape and restores opener focus.
    if (!dialog.open) dialog.showModal();
}

export function close(dialog) {
    if (dialog.open) dialog.close();
}

export function dispose(dialog) {
    close(dialog);
    const handler = handlers.get(dialog);
    if (handler) dialog.removeEventListener('click', handler);
    handlers.delete(dialog);
}
