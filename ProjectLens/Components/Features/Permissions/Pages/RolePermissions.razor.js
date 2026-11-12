export function observeSelection(filters) {
    const dropdown = filters?.querySelector(".permission-compact-select");
    if (!dropdown) return { disconnect() {} };
    let frame = 0;

    function scheduleFit() {
        if (frame) return;
        frame = requestAnimationFrame(() => {
            frame = 0;
            fitSelectedChips(dropdown);
        });
    }

    const resize = new ResizeObserver(scheduleFit);
    resize.observe(dropdown);
    const changes = new MutationObserver(scheduleFit);
    changes.observe(dropdown, { childList: true, characterData: true, subtree: true });
    scheduleFit();

    return {
        disconnect() {
            resize.disconnect();
            changes.disconnect();
            cancelAnimationFrame(frame);
        }
    };
}

function fitSelectedChips(dropdown) {
    const row = dropdown.querySelector(".rz-dropdown-chips-wrapper");
    if (!row) return;

    const chips = Array.from(row.children);
    delete row.dataset.selectionOverflow;
    chips.forEach(chip => chip.removeAttribute("data-selection-hidden"));
    if (chips.length <= 1 || row.scrollWidth <= row.clientWidth) return;

    const available = row.clientWidth;
    const gap = parseFloat(getComputedStyle(row).columnGap) || 0;
    const widths = chips.map(chip => chip.getBoundingClientRect().width);
    let visible = 1;
    let used = widths[0];

    while (visible < chips.length - 1) {
        row.dataset.selectionOverflow = chips.length - visible - 1;
        const badgeWidth = parseFloat(getComputedStyle(row, "::after").width);
        if (used + widths[visible] + 2 * gap + badgeWidth > available) break;
        used += widths[visible] + gap;
        visible++;
    }

    row.dataset.selectionOverflow = chips.length - visible;
    chips.slice(visible).forEach(chip => chip.setAttribute("data-selection-hidden", ""));
}
