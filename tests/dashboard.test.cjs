const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const path = require('node:path');

const html = fs.readFileSync(path.join(__dirname, '../Jellyfin.Plugin.TrickplayMonitor/Configuration/monitor.html'), 'utf8');
const script = html.match(/<script type="text\/javascript">([\s\S]*?)<\/script>/)[1];

class Element {
    constructor(tag = 'div') {
        this.tagName = tag;
        this.children = [];
        this.dataset = {};
        this.style = {};
        this.className = '';
        this.listeners = new Map();
        this.classList = { remove() {}, toggle() {} };
    }
    append(...children) { this.children.push(...children); }
    replaceChildren(...children) { this.children = children; }
    addEventListener(name, callback) { this.listeners.set(name, callback); }
    removeEventListener(name) { this.listeners.delete(name); }
    dispatch(name) { this.listeners.get(name)?.(); }
    click() { if (!this.disabled) this.dispatch('click'); }
}

function fixture(status = { stage: 'Idle', available: true }, historyCount = 25) {
    const elements = new Map([...html.matchAll(/id="([^"]+)"/g)].map(match => ['#' + match[1], new Element()]));
    const page = elements.get('#TrickplayMonitorPage');
    page.querySelector = selector => elements.get(selector);
    page.querySelectorAll = selector => {
        const result = [];
        function visit(element) {
            if (element.className.split(' ').includes(selector.slice(1))) result.push(element);
            element.children.forEach(visit);
        }
        elements.forEach(visit);
        return result;
    };
    const document = new Element();
    document.hidden = false;
    document.querySelector = () => page;
    document.createElement = tag => new Element(tag);
    const requests = [];
    const timers = new Map();
    let nextTimer = 0;
    const addTimer = (callback, delay) => {
        timers.set(++nextTimer, { callback, delay });
        return nextTimer;
    };
    const clearTimer = id => timers.delete(id);
    const history = Array.from({ length: historyCount }, (_, index) => ({
        itemId: 'item-' + index, itemName: index === 1 ? '<script>unsafe</script>' : 'Movie ' + index,
        result: 'Completed', durationSeconds: 60, widths: [320],
        startedAtUtc: '2026-10-16T00:00:00Z', finishedAtUtc: '2026-10-16T00:01:00Z'
    }));
    const api = {
        serverId: () => 'test-server',
        getUrl: value => value,
        getJSON: async url => {
            requests.push(url);
            if (url.endsWith('/Status')) return status;
            if (url.endsWith('/History')) return history;
            if (url.endsWith('/LibrarySummary')) return { available: true, libraryVideoCount: 25, videosWithTrickplay: 25, storedResolutionRecords: 25, configuredWidths: [320] };
            return { status: 'FilesPresent', resolutions: [{ width: 320, existingTiles: 1, expectedTiles: 1, checkedTiles: 1 }] };
        }
    };
    vm.runInNewContext(script, {
        document, ApiClient: api, console,
        window: { setTimeout: addTimer, setInterval: addTimer, clearTimeout: clearTimer, clearInterval: clearTimer }
    });
    return { page, document, elements, requests, timers, history };
}

const flush = () => new Promise(resolve => setImmediate(resolve));

test('all 25 retained outcomes are accessible and each action checks its own item', async () => {
    const f = fixture();
    f.page.dispatch('pageshow');
    await flush();
    assert.equal(f.elements.get('#tmHistory').children.length, 5);
    f.elements.get('#tmHistoryToggle').click();
    const rows = f.elements.get('#tmHistory').children;
    assert.equal(rows.length, 25);
    rows[24].children.at(-1).click();
    await flush();
    assert.ok(f.requests.includes('TrickplayMonitor/Integrity/item-24'));
    assert.match(f.elements.get('#tmIntegrityResult').textContent, /Movie 24:.*Tile files present/);
    assert.equal(rows[1].children[0].children[0].textContent, '<script>unsafe</script>');
    assert.equal(rows[24].children[0].children[0].href, '#/details?id=item-24&serverId=test-server');
});

test('idle refresh slows down and a hidden tab makes no recurring requests', async () => {
    const f = fixture();
    f.page.dispatch('pageshow');
    await flush();
    assert.ok([...f.timers.values()].some(timer => timer.delay === 5000));
    f.document.hidden = true;
    f.document.dispatch('visibilitychange');
    assert.equal(f.timers.size, 0);
    const count = f.requests.length;
    await flush();
    assert.equal(f.requests.length, count);
    f.document.hidden = false;
    f.document.dispatch('visibilitychange');
    await flush();
    assert.ok(f.requests.length > count);
    f.page.dispatch('pagehide');
    assert.equal(f.timers.size, 0);
    assert.equal(f.document.listeners.has('visibilitychange'), false);
});

test('active refresh is fast and old stored metadata is not labeled complete during extraction', async () => {
    const f = fixture({ stage: 'Extracting', available: true, itemId: 'item-0', itemName: 'Movie 0', currentWidth: 320, targetWidths: [320, 640], completedWidths: [320, 640], confirmedWidths: [], progressPercent: 20 });
    f.page.dispatch('pageshow');
    await flush();
    assert.ok([...f.timers.values()].some(timer => timer.delay === 1000));
    const resolutions = f.elements.get('#tmResolutions').children;
    assert.match(resolutions[0].children[1].textContent, /^Extracting/);
    assert.equal(resolutions[1].children[1].textContent, 'Stored metadata');
    assert.equal(f.elements.get('#tmHistory').children[0].children.at(-1).disabled, true);
    assert.equal(f.elements.get('#tmHistory').children[1].children.at(-1).disabled, false);
});

test('post-extraction wording describes waiting for evidence', async () => {
    const f = fixture({ stage: 'Finalizing', available: true, itemName: 'Movie', currentWidth: 320, targetWidths: [320] }, 0);
    f.page.dispatch('pageshow');
    await flush();
    assert.equal(f.elements.get('#tmState').textContent, 'Awaiting confirmation');
    assert.match(f.elements.get('#tmDiagnostic').textContent, /Waiting for newly saved/);
});
