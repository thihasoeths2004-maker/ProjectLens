let footerElement = null;

export function init() {
    footerElement = document.querySelector('.pl-footer');
    if (footerElement) {
        console.log('ProjectLens Footer initialized successfully.');
    }
}

export function dispose() {
    footerElement = null;
}