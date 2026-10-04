let headerElement = null;

export function init() {
    headerElement = document.querySelector('.pl-header');

    // Optional: Add any dynamic event listeners or custom logic here if needed
    if (headerElement) {
        console.log('ProjectLens Header initialized successfully.');
    }
}

export function dispose() {
    headerElement = null;
}