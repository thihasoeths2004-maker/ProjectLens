const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

let passed = 0;
function check(condition, message) {
    assert.ok(condition, message);
    passed++;
    console.log(`PASS: ${message}`);
}

function setup(clickFailure = false) {
    const events = [];
    let resultBlob;
    const anchor = {
        click() { events.push('click'); if (clickFailure) throw new Error('click failed'); },
        remove() { events.push('remove'); }
    };
    const context = {
        window: {}, Blob, console,
        document: {
            createElement(tag) { assert.equal(tag, 'a'); events.push('create'); return anchor; },
            body: { appendChild(element) { assert.equal(element, anchor); events.push('append'); } },
            addEventListener() {}
        },
        URL: {
            createObjectURL(blob) { resultBlob = blob; events.push('url'); return 'blob:excel-test'; },
            revokeObjectURL(url) { assert.equal(url, 'blob:excel-test'); events.push('revoke'); }
        }
    };
    vm.createContext(context);
    vm.runInContext(fs.readFileSync(path.join(__dirname, '../../ProjectLens/wwwroot/js/projectLens.js'), 'utf8'), context);
    return { helper: context.window.projectLensUi.downloadExcel, anchor, events, blob: () => resultBlob };
}

(async () => {
    const fixture = setup();
    let resolveStream;
    const stream = new Promise(resolve => { resolveStream = resolve; });
    const pending = fixture.helper('Selected project.xlsx', { arrayBuffer: () => stream });
    check(fixture.events.length === 0, 'Download waits for the complete .NET stream before creating a file');
    resolveStream(Uint8Array.from([80, 75, 3, 4, 10, 20]).buffer);
    await pending;
    check(fixture.anchor.download === 'Selected project.xlsx' && fixture.anchor.href === 'blob:excel-test',
        'The browser receives the requested Excel filename and blob URL');
    check(fixture.blob().type === 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',
        'Excel downloads use the spreadsheet MIME type');
    check(Buffer.from(await fixture.blob().arrayBuffer()).equals(Buffer.from([80, 75, 3, 4, 10, 20])),
        'Download preserves all workbook bytes');
    check(fixture.events.join(',') === 'url,create,append,click,remove,revoke',
        'Download clicks the anchor and releases the temporary element and object URL');
    const failingStream = setup();
    await assert.rejects(failingStream.helper('test.xlsx', { arrayBuffer: async () => { throw new Error('stream failed'); } }), /stream failed/);
    check(failingStream.events.length === 0, 'A stream failure propagates without creating a partial download');
    const failingClick = setup(true);
    await assert.rejects(failingClick.helper('test.xlsx', { arrayBuffer: async () => new ArrayBuffer(2) }), /click failed/);
    check(failingClick.events.slice(-2).join(',') === 'remove,revoke',
        'A browser click failure still releases the object URL and anchor');
    console.log(`All ${passed} Excel download checks passed.`);
})().catch(error => { console.error(error); process.exitCode = 1; });
