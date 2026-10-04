// TaskCreate.razor.js — restrained reveal motion and phase focus
let observer = null;
let rootElement = null;

export function init(root) {
    if (!root || rootElement === root) return;
    dispose();
    rootElement = root;

    const reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    const reveals = root.querySelectorAll('.reveal:not(.is-visible)');

    if (reducedMotion || !('IntersectionObserver' in window)) {
        reveals.forEach((element) => element.classList.add('is-visible'));
    } else {
        observer = new IntersectionObserver((entries) => {
            entries.forEach((entry) => {
                if (!entry.isIntersecting) return;
                entry.target.classList.add('is-visible');
                observer?.unobserve(entry.target);
            });
        }, { threshold: 0.08, rootMargin: '0px 0px -30px' });

        reveals.forEach((element) => observer.observe(element));
    }

    root.querySelectorAll('.tc-phase').forEach((phase) => {
        phase.addEventListener('focusin', handleFocusIn);
        phase.addEventListener('focusout', handleFocusOut);
    });
}

function handleFocusIn(event) {
    event.currentTarget.classList.add('has-focus');
}

function handleFocusOut(event) {
    if (!event.currentTarget.contains(event.relatedTarget)) {
        event.currentTarget.classList.remove('has-focus');
    }
}

export function dispose() {
    observer?.disconnect();
    observer = null;

    if (rootElement) {
        rootElement.querySelectorAll('.tc-phase').forEach((phase) => {
            phase.removeEventListener('focusin', handleFocusIn);
            phase.removeEventListener('focusout', handleFocusOut);
        });
    }

    rootElement = null;
}
