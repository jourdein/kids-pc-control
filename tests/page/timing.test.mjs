// The faults that depend on when things happen. Run from the top folder: node --test "tests/page/*.test.mjs"
import assert from 'node:assert/strict';
import { test } from 'node:test';
import { lockedByYou, open, openPage } from './fake-page.mjs';

const LOCK = 'POST /api/lock';
const UNLOCK = 'POST /api/unlock';

test('LOCK NOW counts even if the page has only just changed from locked to open', async () => {
    const page = await openPage(lockedByYou);
    assert.equal(page.shown('lock'), false);
    page.pc.state = open;
    await page.wait(3000);
    assert.equal(page.text('headline'), 'Open');

    assert.ok(page.press('lock'));

    assert.deepEqual(page.sent(), [LOCK]);
    assert.equal(page.text('lock'), 'Locking…');
});

test('an unlock tap just after LOCK NOW, or just after the page changed, is ignored', async () => {
    const page = await openPage({ ...open, locked: true, reason: 'break' });
    page.press('lock');
    page.unlock();
    // Answered at once, and without the buttons changing places, so only the press itself can stop the unlock.
    page.pc.requests[0].answer(204);
    await page.wait(699);
    page.unlock();
    await page.settle();
    assert.deepEqual(page.sent(), [LOCK]);

    page.pc.state = lockedByYou;
    await page.wait(3000);
    page.unlock();
    await page.settle();
    assert.deepEqual(page.sent(), [LOCK, UNLOCK]);

    page.pc.state = open;
    page.pc.requests[1].answer(204);
    await page.settle();
    page.unlock();
    await page.settle();
    assert.deepEqual(page.sent(), [LOCK, UNLOCK]);
});

test('a failed LOCK NOW stays on show until LOCK NOW works', async () => {
    const page = await openPage();
    page.press('lock');
    await page.settle();
    page.pc.requests[0].lose();
    await page.settle();
    assert.match(page.text('notice'), /The PC may not be locked/);

    page.press('internet');
    await page.settle();
    page.pc.requests[1].answer(204);
    await page.wait(10_000);
    assert.match(page.text('notice'), /The PC may not be locked/);

    page.press('lock');
    await page.settle();
    page.pc.requests[2].answer(204);
    await page.settle();
    assert.equal(page.text('notice'), '');
});

test('a failure can be dismissed, and does not hide another', async () => {
    const page = await openPage();
    page.press('internet');
    await page.settle();
    page.pc.requests[0].answer(503, { error: 'This could not be saved.' });
    await page.settle();
    page.press('lock');
    await page.settle();
    page.pc.requests[1].lose();
    await page.settle();
    assert.match(page.text('notice'), /The PC may not be locked.*Internet: This could not be saved\./);
    const [, ok] = page.find('notice').querySelectorAll('button');

    // It may have come up under a finger.
    ok.click();
    assert.match(page.text('notice'), /Internet/);
    await page.wait(700);
    ok.click();

    assert.doesNotMatch(page.text('notice'), /Internet/);
    assert.match(page.text('notice'), /The PC may not be locked/);
});

test('an old status is not shown as live when the page is opened again', async () => {
    const page = await openPage(lockedByYou);
    await page.setHidden(true);
    await page.wait(60_000);
    page.pc.held = true;
    await page.setHidden(false);

    assert.equal(page.text('headline'), 'Checking the PC…');
    assert.equal(page.text('link'), '');
    assert.equal(page.text('lock'), 'LOCK NOW');
    assert.equal(page.shown('unlock-box'), false);
    assert.ok(page.press('lock'));
    assert.deepEqual(page.sent(), ['GET /api/state', LOCK]);

    page.pc.held = false;
    page.pc.requests[1].answer(204);
    await page.settle();
    assert.equal(page.text('headline'), 'Locked by you');
    assert.equal(page.text('link'), 'Online');
    assert.equal(page.shown('unlock-box'), true);
});

test('a status that is still fresh is kept when the page is opened again', async () => {
    const page = await openPage();
    await page.setHidden(true);
    await page.wait(5000);
    page.pc.held = true;
    await page.setHidden(false);
    assert.equal(page.text('headline'), 'Open');
});

test('LOCK NOW goes out at once and drops an unlock that is still waiting', async () => {
    const page = await openPage();
    page.press('internet');
    page.unlock();
    await page.settle();
    assert.deepEqual(page.sent(), ['PUT /api/internet']);

    page.press('lock');
    assert.deepEqual(page.sent(), ['PUT /api/internet', LOCK]);

    page.pc.requests[0].answer(204);
    page.pc.requests[1].answer(204);
    await page.settle();
    assert.deepEqual(page.sent(), ['PUT /api/internet', LOCK]);
    assert.equal(page.text('notice'), '');
});

for (const end of ['answered', 'lost'])
    test(`LOCK NOW is sent again after an unlock that was already on its way is ${end}`, async () => {
        const page = await openPage();
        page.unlock();
        await page.settle();
        page.press('lock');
        assert.deepEqual(page.sent(), [UNLOCK, LOCK]);
        page.pc.requests[1].answer(204);
        await page.settle();
        assert.equal(page.text('lock'), 'Locking…');

        if (end === 'answered') page.pc.requests[0].answer(204);
        else page.pc.requests[0].lose();
        await page.settle();
        assert.deepEqual(page.sent(), [UNLOCK, LOCK, LOCK]);

        page.pc.state = lockedByYou;
        page.pc.requests[2].answer(204);
        await page.settle();
        assert.equal(page.text('headline'), 'Locked by you');
        assert.equal(page.text('notice'), '');
    });

test('an unlock pressed after LOCK NOW waits for it', async () => {
    const page = await openPage({ ...open, locked: true, reason: 'break' });
    page.press('lock');
    await page.wait(700);
    page.unlock();
    await page.settle();
    assert.deepEqual(page.sent(), [LOCK]);
    page.pc.requests[0].answer(204);
    await page.settle();
    assert.deepEqual(page.sent(), [LOCK, UNLOCK]);
});

test('an unlock pressed after LOCK NOW also waits for the lock that is sent again', async () => {
    const page = await openPage();
    page.unlock();
    await page.settle();
    page.press('lock');
    await page.wait(700);
    page.find('unlock-next').click();
    page.pc.requests[1].answer(204);
    page.pc.requests[0].answer(204);
    await page.settle();
    assert.deepEqual(page.sent(), [UNLOCK, LOCK, LOCK]);
    page.pc.requests[2].answer(204);
    await page.settle();
    assert.deepEqual(page.sent(), [UNLOCK, LOCK, LOCK, UNLOCK]);
});

test('LOCK NOW drops a timer that is still waiting', async () => {
    const page = await openPage();
    page.press('internet');
    page.find('timer-times').querySelector('button').click();
    await page.settle();
    page.press('lock');
    for (const request of page.pc.requests) request.answer(204);
    await page.settle();
    assert.deepEqual(page.sent(), ['PUT /api/internet', LOCK]);
    assert.equal(page.text('notice'), '');
});

for (const [name, press] of [
    ['Unlock', page => page.unlock()],
    ['Timer', page => page.find('timer-times').querySelector('button').click()],
])
    test(`${name} is not sent if the phone suspended the page while it waited`, async () => {
        const page = await openPage();
        page.press('internet');
        press(page);
        await page.settle();
        page.suspend(3 * 3_600_000);
        page.pc.requests[0].lose();
        await page.settle();
        assert.deepEqual(page.sent(), ['PUT /api/internet']);
        assert.match(page.text('notice'), new RegExp(`${name}: not sent`));
    });

for (const [now, state] of [['open', open], ['locked', lockedByYou]])
    test(`the second lock is not sent hours later, and the page tells if the PC is ${now}`, async () => {
        const page = await openPage();
        page.unlock();
        await page.settle();
        page.press('lock');
        page.pc.requests[1].answer(204);
        await page.settle();
        page.suspend(3 * 3_600_000);
        page.pc.state = state;
        page.pc.requests[0].lose();
        await page.settle();
        assert.deepEqual(page.sent(), [UNLOCK, LOCK]);
        assert.equal(/The PC may not be locked/.test(page.text('notice')), now === 'open');
    });

test('failures take one line for the lock and one for the rest, and none is lost', async () => {
    const page = await openPage({ ...open, apps: [{ id: 'a', name: 'A very long name for a game', blocked: true, processNames: [] }] });
    page.press('internet');
    page.find('apps').querySelector('button').click();
    page.press('lock');
    await page.settle();
    page.pc.requests[1].lose();
    page.pc.requests[0].lose();
    await page.settle();
    page.pc.requests[2].lose();
    await page.settle();
    const rows = () => page.find('notice').children.map(row => row.querySelector('p').textContent);
    assert.deepEqual(rows(), ['The PC may not be locked. Try again.',
        'A very long name for a …: no answer from the PC. Check, then try again. (+1 more)']);
    await page.wait(700);
    page.find('notice').querySelectorAll('button')[1].click();
    assert.match(rows()[1], /^Internet: no answer/);
});
