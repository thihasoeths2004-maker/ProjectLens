// Run with: node tests/ProjectLens.FilterChecks/WBSLocateChecks.cjs
// Exercise the browser helper with Radzen-shaped controls and scroll geometry.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const document = { activeElement: null, getElementById: () => null };
const context = { window: {}, document, console, setTimeout };
vm.runInNewContext(fs.readFileSync(path.join(__dirname, '../../ProjectLens/wwwroot/js/projectLens.js'), 'utf8'), context);
const locate = context.window.projectLensUi.focusWbsEditor;
let checks = 0;
function check(condition, name) { assert.ok(condition, name); checks++; }
function fixture({ controls, grid = true, scoped = true, rect = { left: 450, right: 650, top: 85, bottom: 115 } } = {}) {
    const scrolls = [];
    const focused = [];
    const makeControl = (options = {}) => ({
        tabIndex: options.tabIndex ?? 0,
        matches: () => options.disabled ?? false,
        closest: () => options.ariaDisabled ? {} : null,
        getClientRects: () => options.hidden ? [] : [rect],
        getBoundingClientRect: () => rect,
        focus: function (settings) { focused.push(settings); if (!options.refuseFocus) document.activeElement = this; }
    });
    const elements = (controls ?? [{}]).map(makeControl);
    const viewport = {
        getBoundingClientRect: () => ({ left: 0, right: 600, top: 0, bottom: 300 }),
        querySelector: () => ({ getBoundingClientRect: () => ({ bottom: 70 }) }),
        scrollBy: settings => scrolls.push(settings)
    };
    const row = {
        querySelectorAll: selector => [{ getBoundingClientRect: () => selector.includes('left') ? { right: 80 } : { left: 520 } }]
    };
    const editor = {
        closest: selector => selector === '.task-details-page' ? (scoped ? {} : null)
            : grid ? (selector === 'tr' ? row : viewport) : null,
        querySelectorAll: () => elements,
        scrollIntoView: settings => scrolls.push(settings)
    };
    document.activeElement = null;
    document.getElementById = id => id === 'target' ? editor : null;
    return { elements, scrolls, focused };
}

let f = fixture();
check(locate('target') && document.activeElement === f.elements[0], 'A wrapped date/numeric input receives keyboard focus');
check(f.focused[0].preventScroll && f.scrolls[0].inline === 'center' && f.scrolls[0].block === 'center', 'Locate reveals the field in both scroll directions without a second focus scroll');
check(f.scrolls[1].left === 142 && f.scrolls[1].top === 0, 'Horizontal scrolling clears the frozen right Actions column');
f = fixture({ rect: { left: 0, right: 100, top: 35, bottom: 65 } });
locate('target');
check(f.scrolls[1].left === -92 && f.scrolls[1].top === -47, 'Scrolling clears the frozen left column and sticky header');
f = fixture({ controls: [{ tabIndex: -1 }, {}, { hidden: true }] });
check(locate('target') && document.activeElement === f.elements[1], 'Dropdown focus chooses the combobox and skips its hidden accessibility input');
f = fixture({ grid: false });
check(locate('target') && f.scrolls.length === 1, 'An additional new-phase field outside the grid scrolls into view and focuses');
f = fixture({ controls: [{ disabled: true }] });
check(!locate('target') && f.scrolls.length === 0, 'Disabled editors are not focused or scrolled');
f = fixture({ controls: [{ ariaDisabled: true }] });
check(!locate('target'), 'An aria-disabled dropdown is not focused');
f = fixture({ controls: [{ hidden: true }] });
check(!locate('target'), 'Hidden editors are not focused');
f = fixture({ scoped: false });
check(!locate('target'), 'The helper only acts inside TaskDetails');
f = fixture({ controls: [{ refuseFocus: true }] });
check(!locate('target'), 'A refused browser focus is reported to the caller');
check(!locate('removed-target'), 'A stale target is handled safely');
console.log(`All ${checks} WBS Locate JavaScript checks passed.`);
