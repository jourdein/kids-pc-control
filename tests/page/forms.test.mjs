// What the page keeps and tells when a form's answer is lost or late. Run as timing.test.mjs.
import assert from 'node:assert/strict';
import { test } from 'node:test';
import { open, openPage } from './fake-page.mjs';

const SAVE = 'PUT /api/breaks';
const monday = { day: 'Monday', start: '13:00', end: '15:00' };
const friday = { day: 'Friday', start: '18:00', end: '19:00' };
const withBreaks = { ...open, breaks: [monday] };
const CHANGED = /changed on another device/;

/** Edits Monday to start at noon and, if asked, copies it to another day. */
function edit(page, copyTo) {
    page.find('days').querySelector('button').click();
    page.find('editor-breaks').querySelector('input').enter('12:00');
    if (copyTo) page.box('copy-days', copyTo).click();
}
const times = page => page.find('editor-breaks').querySelectorAll('input').map(input => input.value);

test('after a PIN change without an answer, the PIN screen says which PINs to try', async () => {
    const page = await openPage();
    page.press('change-open');
    page.find('pin-current').enter('123456');
    page.find('pin-next').enter('222222');
    page.find('pin-again').enter('222222');
    page.press('change-save');
    await page.settle();
    page.pc.signedIn = false;
    page.pc.requests[0].lose();
    await page.settle();
    assert.equal(page.shown('sign-in'), true);
    const advice = 'The PIN may have changed. Try the new one first, then the old one.';
    assert.equal(page.text('pin-message'), advice);

    // It is still there after the PC could not be reached for a while.
    page.pc.held = true;
    page.pc.signedIn = true;
    page.find('pin').enter('222222');
    if (!page.sent().includes('POST /api/login')) page.press('sign-in-button');
    await page.settle();
    for (const request of page.pc.requests) request.lose();
    await page.settle();
    page.pc.requests.at(-1).lose();
    await page.settle();
    assert.match(page.text('pin-message'), /^Can't reach the PC/);
    page.pc.signedIn = false;
    await page.wait(3000);
    assert.equal(page.text('pin-message'), advice);
});

test('unsaved breaks are there when the page is opened again, and gone after discarding', async () => {
    const first = await openPage(withBreaks);
    edit(first, 'Friday');
    const page = await openPage(withBreaks, first.stored);
    assert.equal(page.shown('editor'), true);
    assert.equal(page.shown('editor-restored'), true);
    assert.deepEqual(times(page), ['12:00', '15:00']);
    assert.equal(page.box('copy-days', 'Friday').checked, true);

    page.press('editor-cancel');
    page.find('ask').close('yes');
    await page.settle();
    assert.equal(page.shown('editor'), false);
    assert.equal(page.stored.size, 0);
});

test('saving removes the kept breaks', async () => {
    const page = await openPage(withBreaks);
    edit(page);
    assert.equal(page.stored.size, 1);
    page.press('editor-save');
    await page.settle();
    page.pc.requests[0].answer(204);
    await page.settle();
    assert.equal(page.shown('editor'), false);
    assert.equal(page.stored.size, 0);
});

test('unsaved breaks opened again warn if another device changed the day', async () => {
    const first = await openPage(withBreaks);
    edit(first);
    const page = await openPage({ ...open, breaks: [{ ...monday, end: '16:00' }] }, first.stored);
    assert.match(page.text('editor-changed'), CHANGED);
    assert.deepEqual(times(page), ['12:00', '15:00']);
});

for (const [which, breaks] of [
    ['the day being edited', [{ ...monday, end: '16:00' }]],
    ['a day being copied to', [monday, friday]],
])
    test(`saving stops once if another device just changed ${which}`, async () => {
        const page = await openPage(withBreaks);
        edit(page, 'Friday');
        page.pc.state = { ...open, breaks };
        page.press('editor-save');
        await page.settle();
        assert.deepEqual(page.sent(), []);
        assert.match(page.text('editor-changed'), CHANGED);

        page.press('editor-save');
        await page.settle();
        assert.deepEqual(page.sent(), [SAVE]);
        assert.deepEqual(page.pc.requests[0].body, ['Monday', 'Friday'].map(day => ({ day, start: '12:00', end: '15:00' })));
    });

test('changes to a day being copied to are still noticed after opening the page again', async () => {
    const first = await openPage(withBreaks);
    edit(first, 'Friday');
    const page = await openPage({ ...open, breaks: [monday, friday] }, first.stored);
    assert.match(page.text('editor-changed'), CHANGED);
    page.box('copy-days', 'Friday').click();
    assert.equal(page.text('editor-changed'), '');
});

test('a save that got no answer but reached the PC counts as saved', async () => {
    const page = await openPage(withBreaks);
    edit(page);
    page.press('editor-save');
    await page.settle();
    page.pc.state = { ...open, breaks: page.pc.requests[0].body };
    page.pc.requests[0].lose();
    await page.settle();
    assert.equal(page.shown('editor'), false);
    assert.equal(page.text('notice'), '');
    assert.equal(page.text('news'), 'Breaks saved.');
    assert.equal(page.stored.size, 0);
});

test('editing the program name clears an app name from the list, but not a typed one', async () => {
    const page = await openPage();
    page.press('add-open');
    page.pc.requests[0].answer(200, ['chrome']);
    await page.settle();
    page.button('running', 'chrome').click();
    assert.equal(page.find('app-name').value, 'chrome');
    page.find('app-process').enter('roblox');
    assert.equal(page.find('app-name').value, '');
    page.find('app-name').enter('Mine');
    page.find('app-process').enter('minecraft');
    assert.equal(page.find('app-name').value, 'Mine');
});

test('the page shows which version the PC runs', async () => {
    const page = await openPage();
    assert.equal(page.text('version'), 'Version 1.2.3');
});
