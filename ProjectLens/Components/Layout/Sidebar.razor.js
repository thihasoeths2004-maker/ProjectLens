let sidebar = null;
let keydownHandler = null;

function getLinks() {
    return Array.from(sidebar?.querySelectorAll('.pl-sidebar__link') ?? []);
}

export function init(element) {
    dispose();
    sidebar = element;

    if (!sidebar) return;

    keydownHandler = (event) => {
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

    sidebar.addEventListener('keydown', keydownHandler);
    sync(sidebar.classList.contains('sidebar-expanded'));
}

export function sync(expanded) {
    if (!sidebar) return;

    sidebar.setAttribute('data-expanded', String(Boolean(expanded)));
    sidebar.querySelectorAll('.pl-sidebar__link').forEach((link) => {
        const label = link.getAttribute('data-label') ?? '';
        link.setAttribute('aria-label', label);
        if (expanded) link.removeAttribute('title');
        else link.setAttribute('title', label);
    });

    sidebar.querySelector('.pl-sidebar__link.is-active')?.scrollIntoView({
        block: 'nearest',
        behavior: 'smooth'
    });
}

export function dispose() {
    if (sidebar && keydownHandler) sidebar.removeEventListener('keydown', keydownHandler);
    sidebar = null;
    keydownHandler = null;
}