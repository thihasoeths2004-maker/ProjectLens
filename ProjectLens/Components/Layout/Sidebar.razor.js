let sidebar = null;
let keydownHandler = null;
let clickHandler = null;
let compactQuery = null;
let mediaHandler = null;
let dotNet = null;
let expandedState = true;
let workspace = null;
let workspaceWasInert = false;
let keyboardTarget = null;

export function focusToggle() {
    document.querySelector('[aria-controls="pl-sidebar"]')?.focus();
}

function dismiss(restoreFocus = false) {
    if (!dotNet) return;
    dotNet.invokeMethodAsync('DismissSidebar').then(() => {
        if (restoreFocus) focusToggle();
    });
}

function getLinks() {
    return Array.from(sidebar?.querySelectorAll('.pl-sidebar__link') ?? []);
}

export function init(element, dotNetReference) {
    dispose();
    sidebar = element;

    if (!sidebar) return;

    dotNet = dotNetReference;
    keyboardTarget = sidebar.ownerDocument ?? document;
    workspace = sidebar.closest?.('#pl-shell')?.querySelector('#pl-content') ?? null;
    workspaceWasInert = workspace?.inert ?? false;
    compactQuery = window.matchMedia('(max-width: 720px)');
    mediaHandler = () => sync(expandedState);
    compactQuery.addEventListener('change', mediaHandler);

    keydownHandler = (event) => {
        if (event.defaultPrevented) return;
        if (event.key === 'Escape' && expandedState && compactQuery.matches) {
            event.preventDefault();
            dismiss(true);
            return;
        }
        if (!['ArrowDown', 'ArrowUp', 'Home', 'End'].includes(event.key)) return;

        const links = getLinks();
        if (!links.length || !links.includes(document.activeElement)) return;

        event.preventDefault();
        const currentIndex = links.indexOf(document.activeElement);
        let nextIndex = currentIndex;

        if (event.key === 'ArrowDown') nextIndex = (currentIndex + 1) % links.length;
        if (event.key === 'ArrowUp') nextIndex = (currentIndex - 1 + links.length) % links.length;
        if (event.key === 'Home') nextIndex = 0;
        if (event.key === 'End') nextIndex = links.length - 1;

        links[nextIndex]?.focus();
    };

    clickHandler = (event) => {
        // Leave normal link navigation intact; reveal the destination on mobile.
        if (compactQuery.matches && expandedState && event.target.closest('.pl-sidebar__link')) {
            dismiss();
        }
    };

    keyboardTarget.addEventListener('keydown', keydownHandler);
    sidebar.addEventListener('click', clickHandler);
    sync(sidebar.classList.contains('sidebar-expanded'));
}

export function sync(expanded) {
    if (!sidebar) return;

    expandedState = Boolean(expanded);
    if (workspace) workspace.inert = workspaceWasInert || (compactQuery.matches && expandedState);

    sidebar.setAttribute('data-expanded', String(Boolean(expanded)));
    sidebar.querySelectorAll('.pl-sidebar__link').forEach((link) => {
        const label = link.getAttribute('data-label') ?? '';
        link.setAttribute('aria-label', label);
        // Radzen owns the visible tooltip; retain the accessible link name.
        link.removeAttribute('title');
    });

    sidebar.querySelector('.pl-sidebar__link.is-active')?.scrollIntoView({
        block: 'nearest',
        behavior: window.matchMedia('(prefers-reduced-motion: reduce)').matches ? 'instant' : 'smooth'
    });
}

export function dispose() {
    if (keyboardTarget && keydownHandler) keyboardTarget.removeEventListener('keydown', keydownHandler);
    if (sidebar && clickHandler) sidebar.removeEventListener('click', clickHandler);
    if (compactQuery && mediaHandler) compactQuery.removeEventListener('change', mediaHandler);
    if (workspace) workspace.inert = workspaceWasInert;
    sidebar = null;
    keydownHandler = null;
    clickHandler = null;
    compactQuery = null;
    mediaHandler = null;
    dotNet = null;
    workspace = null;
    keyboardTarget = null;
}
