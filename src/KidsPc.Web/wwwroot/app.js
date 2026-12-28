// The control page. The PC is always right: after every action the page reads its state again and shows
// that, never what the action was meant to do. Names come from the PC, so they are only ever set as text.

const POLL_EVERY = 3000;
const GIVE_UP_AFTER = 5000;
const DAYS = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'];

const UNREACHABLE = "Can't reach the PC. It may be off or asleep.";
const NO_ANSWER = "The PC didn't answer, so this may not have happened. Check what the page shows, then try again.";
const FAILED = 'Something went wrong. Try again.';

const $ = id => document.getElementById(id);

/** Makes an element. Children that are strings become text, never HTML. */
function make(tag, properties = {}, ...children) {
    const element = document.createElement(tag);
    for (const [name, value] of Object.entries(properties))
        if (name in element) element[name] = value;
        else element.setAttribute(name, value);
    element.append(...children);
    return element;
}

/** Changes text only if it is different, so that screen readers are not told the same thing again. */
function setText(element, text) {
    if (element.textContent !== text) element.textContent = text;
}

const isShown = element => element.isConnected && element.getClientRects().length > 0;

/** Gives the focus back after the page took it away, unless that would scroll the page under a finger. */
function refocus(element) {
    const { top, bottom } = element.getBoundingClientRect();
    if (isShown(element) && bottom > 0 && top < innerHeight) element.focus({ preventScroll: true });
}

// ---- Talking to the PC ----

/** Throws if there is no complete answer in time. */
async function request(method, path, body) {
    const response = await fetch(path, {
        method,
        cache: 'no-store',
        headers: body === undefined ? {} : { 'Content-Type': 'application/json' },
        body: body === undefined ? undefined : JSON.stringify(body),
        signal: AbortSignal.timeout(GIVE_UP_AFTER),
    });
    const text = await response.text();
    let data = null;
    try {
        data = JSON.parse(text);
    } catch {
        // Not every answer has a body.
    }
    return { ok: response.ok, status: response.status, data };
}

let state = null;       // The latest state from the PC.
let view = 'waiting';   // 'waiting' until the PC first answers, then 'pin' or 'control'.
let offline = false;
let latest = 0;         // Numbers the state requests. Only the reply to the newest one counts.
let pending = 0;        // Actions not answered yet. There are no polls meanwhile: they would show old news.
let pollTimer = 0;

function stopPolling() {
    clearTimeout(pollTimer);
    latest++;
}

async function refresh() {
    stopPolling();
    const mine = latest;
    let reply = null;
    try {
        reply = await request('GET', '/api/state');
    } catch {
        // No answer is handled below.
    }
    if (mine !== latest) return;

    if (reply?.ok && reply.data) show(reply.data);
    else if (reply?.status === 401) showSignIn();
    else showUnreachable();

    // The PIN screen has nothing to keep up to date, unless it is waiting for the PC to come back.
    if (!document.hidden && !pending && (view === 'control' || offline))
        pollTimer = setTimeout(refresh, POLL_EVERY);
}

document.addEventListener('visibilitychange', () => {
    if (pending || signingIn) return;
    if (document.hidden) stopPolling();
    else if (view !== 'pin' || offline) refresh();
});

function setBusy(button, busy) {
    if (busy) {
        button.dataset.label = button.textContent;
        if (button.dataset.busy) button.textContent = button.dataset.busy;
        button.setAttribute('aria-busy', 'true');
    } else {
        button.removeAttribute('aria-busy');
        if (button.dataset.busy) button.textContent = button.dataset.label;
    }
}

const isBusy = button => button.getAttribute('aria-busy') === 'true';

/** Changes a button's words, or what they go back to if it is busy. */
function setLabel(button, text) {
    if (isBusy(button)) button.dataset.label = text;
    else setText(button, text);
}

let queue = Promise.resolve();

/**
 * Asks the PC to do something, one thing at a time and in the order pressed, then shows its new state.
 * Returns whether the PC did it, which it also did if it could only not save it.
 */
async function act(button, work, { refused, done } = {}) {
    if (isBusy(button)) return false;
    setBusy(button, true);
    setMessage('');
    pending++;
    stopPolling();

    const answer = queue.then(work).catch(() => null);
    queue = answer;
    const reply = await answer;
    pending--;

    const applied = reply !== null && (reply.ok || reply.status === 503);
    if (reply === null) setMessage(NO_ANSWER);
    else if (reply.ok) setMessage(done ?? '', 'good');
    // A wrong PIN and a lost session look the same here. Reading the state tells which it was.
    else if (reply.status === 401 && refused) setMessage(refused);
    else if (reply.status === 401) showSignIn();
    else if (reply.data?.pausedUntil) setMessage(pausedText(reply.data.pausedUntil));
    else setMessage(reply.data?.error ?? FAILED);

    if (!pending && view !== 'pin') await refresh();
    setBusy(button, false);
    return applied;
}

// ---- Messages near the top ----

const GOOD_NEWS_FOR = 6000;

let message = { text: '', kind: 'bad' };
let messageTimer = 0;

function setMessage(text, kind = 'bad') {
    clearTimeout(messageTimer);
    if (text && kind === 'good') messageTimer = setTimeout(() => setMessage(''), GOOD_NEWS_FOR);
    message = { text, kind };
    showMessage();
}

function showMessage() {
    const { text, kind } = offline ? { text: UNREACHABLE, kind: 'bad' } : message;
    const notice = $('notice');
    if ((notice.firstElementChild?.dataset.text ?? '') === text) return;
    if (!text) {
        notice.replaceChildren();
        return;
    }
    const box = make('div', { className: kind }, make('p', {}, text));
    box.dataset.text = text;
    if (!offline)
        box.append(make('button', { type: 'button', onclick: () => setMessage('') }, 'OK'));
    notice.replaceChildren(box);
}

/** Asks a yes or no question. Anything but the yes button means no. */
function ask({ title, text, yes, no }) {
    const dialog = $('ask');
    $('ask-title').textContent = title;
    $('ask-text').textContent = text;
    $('ask-yes').textContent = yes;
    $('ask-no').textContent = no;
    dialog.returnValue = '';
    // Not in the HTML, where the browser would try to focus it as the page opens.
    $('ask-no').autofocus = true;
    dialog.showModal();
    return new Promise(resolve =>
        dialog.addEventListener('close', () => resolve(dialog.returnValue === 'yes'), { once: true }));
}

function closeQuestion() {
    if ($('ask').open) $('ask').close('no');
}

// ---- Times, always in the PC's time zone ----

function inZone(moment) {
    const options = {
        year: 'numeric', month: 'numeric', day: 'numeric', hour: 'numeric', minute: 'numeric', hourCycle: 'h23',
    };
    let format;
    try {
        format = new Intl.DateTimeFormat('en-GB', { ...options, timeZone: state?.timeZone });
    } catch {
        // This browser does not know the zone, so use its own.
        format = new Intl.DateTimeFormat('en-GB', options);
    }
    const parts = Object.fromEntries(format.formatToParts(new Date(moment)).map(p => [p.type, Number(p.value)]));
    return { ...parts, date: new Date(Date.UTC(parts.year, parts.month - 1, parts.day)) };
}

const half = hour => (hour < 12 ? 'am' : 'pm');
const clock = (hour, minute) => `${hour % 12 || 12}:${String(minute).padStart(2, '0')}`;

/** Such as "3:00pm", "3:00pm tomorrow" or "3:00pm on Thursday". */
function when(moment, now = state?.now ?? Date.now()) {
    const { hour, minute, date } = inZone(moment);
    const time = clock(hour, minute) + half(hour);
    const days = Math.round((date - inZone(now).date) / 86_400_000);
    if (days === 0) return time;
    if (days === 1) return `${time} tomorrow`;
    const near = days > 1 && days < 7;
    const day = new Intl.DateTimeFormat('en-GB', {
        weekday: 'long', timeZone: 'UTC', ...(near ? {} : { day: 'numeric', month: 'long' }),
    }).format(date);
    return `${time} on ${day}`;
}

/** Such as "1–3pm" or "10pm–7am next day". */
function range({ start, end }) {
    const [from, to] = [start, end].map(time => {
        const [hour, minute] = time.split(':').map(Number);
        return { text: minute ? clock(hour, minute) : String(hour % 12 || 12), half: half(hour) };
    });
    const overnight = end < start;
    const first = from.half === to.half && !overnight ? from.text : from.text + from.half;
    return `${first}–${to.text}${to.half}${overnight ? ' next day' : ''}`;
}

const pausedText = until => `Too many wrong PINs. Try again at ${when(until, Date.now())}.`;

// ---- What the page shows ----

function describe(s) {
    const time = moment => new Date(moment).getTime();
    if (s.locked)
        switch (s.reason) {
            case 'lockNow':
                return ['Locked by you', 'It stays locked until you unlock it.'];
            case 'timer':
                return ['Locked by the timer', 'It stays locked until you unlock it.'];
            case 'away':
                return ['Locked because it is off home Wi-Fi', 'It opens again when it is back on home Wi-Fi.'];
            case 'break':
                return ['Locked for a break', s.until ? `Until ${when(s.until)}, then it opens by itself.`
                    : s.timerAt ? 'The timer will keep it locked after the break.'
                    : 'It may stay locked after the break.'];
            default:
                return ['Locked', ''];
        }

    const timer = s.timerAt && `The timer locks it at ${when(s.timerAt)}.`;
    if (!s.unlockUntil) {
        const next = s.nextBreak ? `Next break: ${when(s.nextBreak)}.` : 'No breaks are set.';
        return ['Open', timer ? `${timer}\n${next}` : next];
    }

    const [until, next] = [time(s.unlockUntil), s.nextBreak && time(s.nextBreak)];
    const after = timer && time(s.timerAt) <= until ? timer
        : !next ? 'No breaks are set.'
        : next === until ? 'The next break starts then.'
        : next < until ? `The break at ${when(s.nextBreak)} will not lock it before then.`
        : `Next break: ${when(s.nextBreak)}.`;
    return [`Unlocked until ${when(s.unlockUntil)}`, timer && after !== timer ? `${timer}\n${after}` : after];
}

function setView(next) {
    view = next;
    $('status').hidden = view === 'pin';
    $('sign-in').hidden = view !== 'pin';
    $('lock-controls').hidden = $('other-controls').hidden = view !== 'control';
    document.querySelector('main').toggleAttribute('data-signed-in', view === 'control');
}

let focusedBefore = null;

function setOffline(next) {
    if (offline === next) return;
    offline = next;
    if (offline) {
        focusedBefore = document.activeElement;
        closeQuestion();
    }
    $('lock-controls').disabled = $('other-controls').disabled = $('sign-in-button').disabled = offline;
    // A disabled button loses the focus.
    if (!offline && document.activeElement === document.body && focusedBefore) refocus(focusedBefore);
    showMessage();
}

function showUnreachable() {
    setOffline(true);
    setText($('link'), 'Not connected');
    if (view === 'pin') return;
    $('pc').dataset.look = 'waiting';
    setText($('headline'), 'No answer');
    setText($('detail'), 'This page keeps trying.');
}

function showSignIn(text) {
    const wasIn = view === 'control';
    stopPolling();
    setOffline(false);
    setText($('link'), '');
    if (view === 'pin') return;
    closeQuestion();
    setMessage('');
    setView('pin');
    $('pc').dataset.look = 'pin';
    $('pin').value = '';
    setText($('pin-message'), text ?? (wasIn ? 'Sign in again to carry on.' : ''));
    $('pin').focus();
}

let changedOver = -Infinity;    // When the PC last went from open to locked or back.

function show(next) {
    const changed = view === 'control' && state?.locked !== next.locked;
    if (changed) changedOver = performance.now();
    const focused = document.activeElement;
    const arriving = view !== 'control';
    state = next;
    setView('control');
    setOffline(false);
    setText($('link'), 'Online');

    const [headline, detail] = describe(state);
    $('pc').dataset.look = state.locked ? 'locked' : 'open';
    setText($('headline'), headline);
    setText($('detail'), detail);
    showLockControls();
    showInternetAndApps();
    showBreaks();

    // Moving a button loses the focus. If the focused one is gone, carry on from the status.
    if (focused !== document.body && (arriving || document.activeElement !== focused || !isShown(focused)))
        refocus(isShown(focused) ? focused : $('status'));
}

// ---- PIN screen ----

let signingIn = false;

const onlyDigits = input => {
    const digits = input.value.replace(/\D/g, '').slice(0, 6);
    if (digits !== input.value) input.value = digits;
};

async function signIn() {
    const pin = $('pin');
    if (signingIn || offline) return;
    if (pin.value.length !== 6) {
        setText($('pin-message'), 'Enter all 6 digits.');
        pin.focus();
        return;
    }
    signingIn = true;
    pin.readOnly = true;
    setBusy($('sign-in-button'), true);
    $('pin-message').textContent = '';
    stopPolling();

    let reply = null;
    try {
        reply = await request('POST', '/api/login', { pin: pin.value });
    } catch {
        // No answer is handled below.
    }
    pin.value = '';
    pin.readOnly = false;
    if (reply === null) {
        // Keeps asking until the PC is back.
        showUnreachable();
        await refresh();
    } else if (reply.ok) {
        await refresh();
        if (view === 'pin' && !offline)
            setText($('pin-message'), 'This browser did not keep the sign-in. Allow cookies for this page.');
    } else {
        setText($('pin-message'), reply.data?.pausedUntil ? pausedText(reply.data.pausedUntil)
            : reply.status === 401 ? 'Wrong PIN. Try again.' : reply.data?.error ?? FAILED);
        pin.focus();
    }
    setBusy($('sign-in-button'), false);
    signingIn = false;
}

$('pin').addEventListener('input', () => {
    onlyDigits($('pin'));
    if ($('pin').value.length === 6) signIn();
});
$('sign-in').addEventListener('submit', event => {
    event.preventDefault();
    signIn();
});

// ---- Lock, unlock and timer ----

function showLockControls() {
    const { locked, reason, timerAt, nextBreak } = state;
    $('lock-controls').toggleAttribute('data-locked', locked);
    if (locked && $('lock-box').previousElementSibling !== $('unlock-box')) $('lock-box').before($('unlock-box'));
    if (!locked && $('timer-box').nextElementSibling !== $('unlock-box')) $('timer-box').after($('unlock-box'));

    // Locking again only makes a difference if the PC would otherwise open by itself.
    $('lock-box').hidden = locked && reason !== 'break' && reason !== 'away';
    $('lock').classList.toggle('lock', !locked);
    setLabel($('lock'), locked ? 'Keep locked until I unlock it' : 'LOCK NOW');

    setText($('unlock-title'), locked ? 'Unlock for' : 'Keep unlocked, even in a break');
    setLabel($('unlock-next'), nextBreak ? `Until next break\n${when(nextBreak)}` : '24 hours');

    $('timer-box').hidden = locked && (reason === 'timer' || !timerAt);
    $('timer-times').hidden = locked;
    setText($('timer-title'), locked ? 'Timer' : 'Lock in');
    $('timer-set').hidden = !timerAt;
    if (timerAt) setText($('timer-text'), `Locks at ${when(timerAt)}`);
}

/** Whether the buttons have only just moved, when a second tap may land on one that was not there. */
const justMoved = () => performance.now() - changedOver < 700;

$('lock').addEventListener('click', () => {
    if (!justMoved()) act($('lock'), () => request('POST', '/api/lock'));
});
for (const button of $('unlock-box').querySelectorAll('button'))
    button.addEventListener('click', () => {
        const minutes = button.dataset.minutes ? Number(button.dataset.minutes) : null;
        if (!justMoved()) act(button, () => request('POST', '/api/unlock', { minutes }));
    });
for (const button of $('timer-times').querySelectorAll('button'))
    button.addEventListener('click', () => {
        if (!justMoved()) act(button, () => request('POST', '/api/timer', { minutes: Number(button.dataset.minutes) }));
    });
$('timer-cancel').addEventListener('click', () => {
    if (!justMoved()) act($('timer-cancel'), () => request('DELETE', '/api/timer'));
});

// ---- Internet and apps ----

function showSwitch(button, word, on, [onText, offText]) {
    button.setAttribute('aria-checked', String(on));
    word.classList.toggle('off', !on);
    setText(word, on ? onText : offText);
}

const appRows = new Map();

function appRow(app) {
    const ids = { name: `app-${app.id}-name`, word: `app-${app.id}-word` };
    const name = make('h3', { id: ids.name });
    const word = make('p', { id: ids.word, className: 'word' });
    const toggle = make('button', {
        type: 'button', role: 'switch', 'aria-labelledby': ids.name, 'aria-describedby': ids.word,
    });
    const remove = make('button', { type: 'button', className: 'remove', 'data-busy': 'Removing…' }, 'Remove');
    const path = `/api/apps/${encodeURIComponent(app.id)}`;
    const row = { element: make('li', {}, make('div', { className: 'what' }, name, word), toggle, remove), app };

    row.show = () => {
        setText(name, row.app.name);
        remove.setAttribute('aria-label', `Remove ${row.app.name}`);
        showSwitch(toggle, word, !row.app.blocked, ['Allowed', 'Blocked']);
    };
    toggle.addEventListener('click', () => {
        const blocked = !row.app.blocked;
        act(toggle, () => request('PUT', path, { blocked }));
    });
    remove.addEventListener('click', async () => {
        const sure = await ask({
            title: `Remove ${row.app.name}?`,
            text: 'It leaves this list and is no longer blocked.',
            yes: 'Remove',
            no: 'Keep it',
        });
        if (sure && await act(remove, () => request('DELETE', path)) && view === 'control') $('add-open').focus();
    });
    return row;
}

function showInternetAndApps() {
    showSwitch($('internet'), $('internet-word'), state.internetOn, ['On', 'Off']);

    const ids = new Set(state.apps.map(app => app.id));
    for (const [id, row] of appRows)
        if (!ids.has(id)) {
            row.element.remove();
            appRows.delete(id);
        }
    for (const app of state.apps) {
        // Rows are kept, so that a poll does not take the focus away.
        if (!appRows.has(app.id)) {
            appRows.set(app.id, appRow(app));
            $('apps').append(appRows.get(app.id).element);
        }
        const row = appRows.get(app.id);
        row.app = app;
        row.show();
    }
}

$('internet').addEventListener('click', () => {
    const on = !state.internetOn;
    act($('internet'), () => request('PUT', '/api/internet', { on }));
});

function openPanel(button, panel, open) {
    button.setAttribute('aria-expanded', String(open));
    button.hidden = open;
    panel.hidden = !open;
    if (!open && view === 'control') button.focus({ preventScroll: true });
}

const bare = process => process.trim().replace(/\.exe$/i, '').toLowerCase();

function markChosen() {
    for (const button of $('running').querySelectorAll('button'))
        button.setAttribute('aria-pressed', String(button.textContent === $('app-process').value));
}

function clearAddError() {
    $('add-error').textContent = '';
    $('app-process').removeAttribute('aria-invalid');
    markChosen();
}

async function openAdd() {
    openPanel($('add-open'), $('add'), true);
    $('add').reset();
    $('running').replaceChildren();
    clearAddError();
    $('running-message').textContent = 'Looking…';
    $('app-process').focus({ preventScroll: true });
    $('add').scrollIntoView({ block: 'nearest' });

    let reply = null;
    try {
        reply = await request('GET', '/api/running-apps');
    } catch {
        // No answer is handled below.
    }
    if (reply?.status === 401) {
        showSignIn();
        return;
    }
    if (!reply?.ok || !Array.isArray(reply.data)) {
        $('running-message').textContent = "Couldn't get the list. You can still type a name.";
        return;
    }
    const listed = new Set(state.apps.flatMap(app => app.processNames).map(bare));
    const names = [...new Set(reply.data)].filter(name => !listed.has(bare(name)))
        .sort((a, b) => a.localeCompare(b));
    $('running-message').textContent = names.length ? '' : 'No other apps are open.';
    $('running').replaceChildren(...names.map(name => make('li', {}, make('button', {
        type: 'button',
        onclick: () => {
            $('app-process').value = name;
            $('app-name').value = name;
            clearAddError();
        },
    }, name))));
    markChosen();
}

$('add-open').addEventListener('click', openAdd);
$('add-cancel').addEventListener('click', () => openPanel($('add-open'), $('add'), false));
$('app-process').addEventListener('input', clearAddError);
$('add').addEventListener('submit', async event => {
    event.preventDefault();
    const processName = $('app-process').value.trim();
    if (!processName) {
        $('add-error').textContent = 'Choose an app or type its program name.';
        $('app-process').setAttribute('aria-invalid', 'true');
        $('app-process').focus();
        return;
    }
    const name = $('app-name').value.trim() || processName.replace(/\.exe$/i, '');
    const added = await act($('add-save'), () => request('POST', '/api/apps', { name, processName }),
        { done: 'The app is now blocked.' });
    if (added) openPanel($('add-open'), $('add'), false);
});

// ---- Breaks ----

const byStart = (a, b) => (a.start < b.start ? -1 : a.start > b.start ? 1 : 0);
const breaksOn = (breaks, day) => breaks.filter(b => b.day === day).sort(byStart)
    .map(({ start, end }) => ({ start, end }));
const same = (a, b) => JSON.stringify(a) === JSON.stringify(b);

const dayRows = new Map(DAYS.map(day => {
    const text = make('p');
    const edit = make('button', { type: 'button', 'aria-label': `Edit ${day}`, onclick: () => openEditor(day) }, 'Edit');
    const element = make('li', {}, make('div', { className: 'day' }, make('h3', {}, day), text, edit));
    $('days').append(element);
    return [day, { element, text, edit }];
}));

// The day being edited: { day, before, rows: [{ start, end, note }], saving }. Polls never touch its rows.
let draft = null;

const draftBreaks = () => draft.rows.map(row => ({ start: row.start.value, end: row.end.value }));
const copyDays = () => [...$('copy-days').querySelectorAll('input:checked')].map(box => box.value);
const isEdited = () => draft !== null && (!same(draftBreaks(), draft.before) || copyDays().length > 0);

function showBreaks() {
    for (const [day, row] of dayRows) {
        const breaks = breaksOn(state.breaks, day);
        setText(row.text, breaks.length ? breaks.map(range).join(', ') : 'No breaks');
        row.text.classList.toggle('none', !breaks.length);
    }
    if (!draft || draft.saving) return;

    const now = breaksOn(state.breaks, draft.day);
    if (!same(now, draft.before) && !isEdited()) fillEditor(now);
    setText($('editor-changed'), same(now, draft.before) ? ''
        : 'These breaks were changed on another device. Saving replaces them with the ones here.');
}

let breakCount = 0;

function addBreak({ start, end }) {
    const id = `break-${++breakCount}`;
    const time = (part, value) => make('input', {
        type: 'time', id: `${id}-${part}`, value, required: true, 'aria-describedby': `${id}-note`,
        oninput: () => showNote(row),
    });
    const row = {
        start: time('start', start),
        end: time('end', end),
        note: make('p', { id: `${id}-note`, className: 'note' }),
    };
    row.element = make('li', { className: 'break' },
        make('div', { className: 'field' }, make('label', { htmlFor: `${id}-start` }, 'From'), row.start),
        make('div', { className: 'field' }, make('label', { htmlFor: `${id}-end` }, 'To'), row.end),
        row.note,
        make('button', {
            type: 'button',
            className: 'remove',
            onclick: () => {
                draft.rows.splice(draft.rows.indexOf(row), 1);
                row.element.remove();
                $('editor-empty').hidden = draft.rows.length > 0;
                $('editor-add').focus();
            },
        }, 'Remove'));
    draft.rows.push(row);
    $('editor-breaks').append(row.element);
    $('editor-empty').hidden = true;
    showNote(row);
    return row;
}

function showNote(row, error = '') {
    const { value: start } = row.start;
    const { value: end } = row.end;
    row.note.classList.toggle('error', error !== '');
    setText(row.note, error || (start && end && end < start ? 'Ends next day' : ''));
    for (const input of [row.start, row.end])
        if (error) input.setAttribute('aria-invalid', 'true');
        else input.removeAttribute('aria-invalid');
}

function fillEditor(breaks) {
    draft.before = breaks;
    draft.rows = [];
    $('editor-breaks').replaceChildren();
    $('editor-empty').hidden = false;
    breaks.forEach(addBreak);
}

const discard = () => ask({
    title: `Discard your changes to ${draft.day}?`,
    text: 'They have not been saved.',
    yes: 'Discard',
    no: 'Keep editing',
});

async function openEditor(day) {
    if (draft?.saving || (isEdited() && !await discard())) return;
    closeEditor();
    draft = { day, before: [], rows: [], saving: false };
    $('editor-title').textContent = `Breaks on ${day}`;
    $('editor-changed').textContent = '';
    $('copy-days').replaceChildren(...DAYS.filter(other => other !== day).map(other =>
        make('label', {}, make('input', { type: 'checkbox', value: other }), other)));
    fillEditor(breaksOn(state.breaks, day));

    const row = dayRows.get(day);
    row.element.append($('editor'));
    row.edit.hidden = true;
    $('editor').hidden = false;
    (draft.rows[0]?.start ?? $('editor-add')).focus({ preventScroll: true });
    $('editor').scrollIntoView({ block: 'nearest' });
}

function closeEditor() {
    if (!draft) return;
    const { edit } = dayRows.get(draft.day);
    draft = null;
    $('editor').hidden = true;
    edit.hidden = false;
    if (view === 'control') edit.focus({ preventScroll: true });
}

$('editor-add').addEventListener('click', () => addBreak({ start: '', end: '' }).start.focus());
$('editor-cancel').addEventListener('click', async () => {
    if (!isEdited() || await discard()) closeEditor();
});
$('editor').addEventListener('submit', async event => {
    event.preventDefault();
    if (draft.saving) return;
    for (const row of draft.rows) {
        const { value: start } = row.start;
        const { value: end } = row.end;
        showNote(row, !start || !end ? 'Set both times.'
            : start === end ? 'A break must start and end at different times.' : '');
    }
    const wrong = draft.rows.find(row => row.start.hasAttribute('aria-invalid'));
    if (wrong) {
        (wrong.start.value ? wrong.end : wrong.start).focus();
        return;
    }

    const days = [draft.day, ...copyDays()];
    const breaks = draftBreaks();
    const editing = draft;
    draft.saving = true;
    $('editor').inert = true;
    const saved = await act($('editor-save'), async () => {
        // All the days are sent together, so start from what the other days are now.
        const now = await request('GET', '/api/state');
        if (!now.ok) return now;
        const all = [...now.data.breaks.filter(b => !days.includes(b.day)),
            ...days.flatMap(day => breaks.map(b => ({ day, ...b })))];
        all.sort((a, b) => DAYS.indexOf(a.day) - DAYS.indexOf(b.day) || byStart(a, b));
        return request('PUT', '/api/breaks', all);
    }, { done: 'Breaks saved.' });
    $('editor').inert = false;
    editing.saving = false;
    if (saved) closeEditor();
    else if (view === 'control') $('editor-save').focus({ preventScroll: true });
});

window.addEventListener('beforeunload', event => {
    if (isEdited()) event.preventDefault();
});

// ---- Changing the PIN ----

const pinFields = ['pin-current', 'pin-next', 'pin-again'].map($);

function refusePin(field, text) {
    $('change-error').textContent = text;
    field.setAttribute('aria-invalid', 'true');
    field.focus();
}

function closeChange() {
    $('change').reset();
    openPanel($('change-open'), $('change'), false);
}

$('change-open').addEventListener('click', () => {
    openPanel($('change-open'), $('change'), true);
    $('change-error').textContent = '';
    pinFields.forEach(field => field.removeAttribute('aria-invalid'));
    $('pin-current').focus();
});
$('change-cancel').addEventListener('click', closeChange);
for (const field of pinFields)
    field.addEventListener('input', () => {
        onlyDigits(field);
        field.removeAttribute('aria-invalid');
        $('change-error').textContent = '';
    });
$('change').addEventListener('submit', async event => {
    event.preventDefault();
    const [current, next, again] = pinFields.map(field => field.value);
    if (current.length !== 6) return refusePin($('pin-current'), 'Enter the current PIN, all 6 digits.');
    if (next.length !== 6) return refusePin($('pin-next'), 'A PIN must be exactly 6 digits.');
    if (next !== again) return refusePin($('pin-again'), 'The two new PINs are different.');

    const changed = await act($('change-save'), () => request('PUT', '/api/pin', { current, next }),
        { refused: 'The current PIN is wrong, so the PIN was not changed.', done: 'PIN changed.' });
    if (changed) closeChange();
    else if (view === 'control') $('pin-current').select();
});

refresh();
