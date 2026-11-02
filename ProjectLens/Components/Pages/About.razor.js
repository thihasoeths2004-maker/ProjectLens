// About owns this preference; it never changes the shell's language or user profile.
const key = 'projectlens.about.language';
const supported = language => ['en', 'my', 'ja'].includes(language);

export function readLanguage() {
    try {
        const language = window.sessionStorage.getItem(key);
        return supported(language) ? language : 'en';
    } catch {
        return 'en';
    }
}

export function writeLanguage(language) {
    try {
        window.sessionStorage.setItem(key, supported(language) ? language : 'en');
    } catch {
        // Disabled/full storage is optional: Blazor retains the current visit's selection.
    }
}

