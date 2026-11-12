let cleanup = null;

import '/js/atlas-session.js?v=2';

export function init(headerElement, dotNetReference) {
    dispose();
    if (!headerElement) return;

    const wrapper = headerElement.querySelector('.pl-header__profile-wrapper');
    const trigger = wrapper?.querySelector('.pl-header__profile');
    if (!wrapper || !trigger) return;

    const dismiss = (restoreFocus = false) => {
        if (trigger.getAttribute('aria-expanded') !== 'true') return;
        // The circuit may disconnect while a document event is in flight.
        dotNetReference.invokeMethodAsync('DismissProfileMenu').catch(() => {});
        if (restoreFocus) trigger.focus({ preventScroll: true });
    };
    const onPointerDown = event => {
        if (!wrapper.contains(event.target)) dismiss();
    };
    const onKeyDown = event => {
        if (event.key === 'Escape' && trigger.getAttribute('aria-expanded') === 'true') {
            event.preventDefault();
            dismiss(true);
        }
    };
    const onFocusOut = event => {
        if (!wrapper.contains(event.relatedTarget)) dismiss();
    };

    const dialog = headerElement.querySelector('.pl-header__logout-dialog');
    let previousOverflow = null;
    const unlockScroll = () => {
        if (previousOverflow === null) return;
        document.documentElement.style.overflow = previousOverflow;
        previousOverflow = null;
    };
    const onDialogClose = () => {
        unlockScroll();
        // The menu's Logout button is hidden after opening the confirmation.
        trigger.focus({ preventScroll: true });
    };
    const onDialogClick = event => {
        if (event.target !== dialog) return;
        const bounds = dialog.getBoundingClientRect();
        if (event.clientX < bounds.left || event.clientX > bounds.right ||
            event.clientY < bounds.top || event.clientY > bounds.bottom) dialog.close();
    };
    const onDialogOpen = () => {
        if (previousOverflow === null) previousOverflow = document.documentElement.style.overflow;
        document.documentElement.style.overflow = 'hidden';
    };

    document.addEventListener('pointerdown', onPointerDown);
    wrapper.addEventListener('keydown', onKeyDown);
    wrapper.addEventListener('focusout', onFocusOut);
    dialog?.addEventListener('close', onDialogClose);
    dialog?.addEventListener('click', onDialogClick);
    dialog?.addEventListener('pl-logout-open', onDialogOpen);
    cleanup = () => {
        document.removeEventListener('pointerdown', onPointerDown);
        wrapper.removeEventListener('keydown', onKeyDown);
        wrapper.removeEventListener('focusout', onFocusOut);
        dialog?.removeEventListener('close', onDialogClose);
        dialog?.removeEventListener('click', onDialogClick);
        dialog?.removeEventListener('pl-logout-open', onDialogOpen);
        if (dialog?.open) dialog.close();
        unlockScroll();
    };
}

export function openLogoutConfirmation(dialog) {
    if (!dialog || dialog.open) return;
    // Native modal behavior traps keyboard focus and supports Escape.
    dialog.showModal();
    dialog.dispatchEvent(new Event('pl-logout-open'));
}

export function closeLogoutConfirmation(dialog) {
    if (dialog?.open) dialog.close();
}

export function dispose() {
    cleanup?.();
    cleanup = null;
}
