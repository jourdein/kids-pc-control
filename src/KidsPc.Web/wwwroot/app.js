// The control page. The PC is always right: after every action the page reads its state again and shows
// that, never what the action was meant to do. Names come from the PC, so they are only ever set as text.

const POLL_EVERY = 3000;
const GIVE_UP_AFTER = 5000;
const OLD_NEWS_AFTER = 10_000;
const TOO_LATE_AFTER = 10_000;
const STRAY_FOR = 700;
const DAYS = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'];

const UNREACHABLE = "Can't reach the PC. It may be off or asleep.";
const NO_ANSWER = 'no answer from the PC. Check, then try again.';
const LOCK_NO_ANSWER = 'The PC may not be locked. Try again.';
const TOO_LATE = 'not sent, because it had waited too long. Try again.';
const PIN_NO_ANSWER = "The PC didn't answer, so the PIN may or may not have changed.";
const PIN_IN_DOUBT = 'The PIN may have changed. Try the new one first, then the old one.';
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
let heardAt = 0;        // When it came.
let view = 'waiting';   // 'waiting' until the PC first answers, then 'pin' or 'control'.
let offline = false;
let checking = false;   // The state is too old to show, and a newer one has been asked for.
let latest = 0;         // Numbers the state requests. Only the reply to the newest one counts.
let pending = 0;        // Actions not answered yet. There are no polls meanwhile: they would show old news.
let pollTimer = 0;

function stopPolling() {
    clearTimeout(pollTimer);
    latest++;
}

async function refresh() {
    stopPolling();
    hideOldNews();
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
    if (!document.hidden) hideOldNews();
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

const NOT_SENT = Symbol('not sent');

let queue = Promise.resolve();
let unlocking = null;           // Settles when the unlock now on its way has been answered or given up on.
let lockPresses = 0;
let lockPressedAt = -Infinity;
let locksOnTheirWay = 0;
let lockInDoubt = false;        // Locking again came too late to send, so the next state tells if it is needed.

/**
 * Asks the PC to do something, one thing at a time and in the order pressed, then shows its new state.
 * Returns whether the PC did it, which it also did if it could only not save it, and whether it answered.
 * @param key Which failure this replaces, and clears if it succeeds.
 * @param name What to call it if it fails.
 * @param yields Whether pressing a lock button afterwards overrules it. It is also not sent if it had to wait
 *     too long, as a phone that suspends the page may only wake it hours later.
 */
async function act(button, { key, name, work, refused, done, noAnswer, yields = false }) {
    if (isBusy(button)) return { applied: false, answered: true };
    setBusy(button, true);
    setNews('');
    pending++;
    stopPolling();

    const press = lockPresses;
    const pressedAt = Date.now();
    const overruled = () => yields && press !== lockPresses;
    let tooLate = false;
    const answer = queue.then(() => {
        tooLate = yields && Date.now() - pressedAt > TOO_LATE_AFTER;
        return overruled() || tooLate ? NOT_SENT : work();
    }).catch(() => null);
    queue = answer;
    const reply = await answer;
    pending--;

    if (tooLate && !overruled()) fail(key, `${brief(name)}: ${TOO_LATE}`);
    if (reply !== NOT_SENT && !overruled()) report(reply, { key, name, refused, done, noAnswer });
    if (!pending && view !== 'pin') await refresh();
    signOutNote = '';
    setBusy(button, false);
    return { applied: reply?.ok === true || reply?.status === 503, answered: reply !== null };
}

/**
 * Locks at once, ahead of anything waiting. Unlocks and timers pressed earlier but not yet sent are
 * dropped. One already on its way might reach the PC after this, so then it locks again, unless that is so
 * much later that the parent may not want it any more.
 */
async function lock() {
    const press = ++lockPresses;
    lockPressedAt = performance.now();
    const pressedAt = Date.now();
    lockInDoubt = false;
    if (locksOnTheirWay++ === 0) setBusy($('lock'), true);
    setNews('');
    pending++;
    stopPolling();

    const send = () => request('POST', '/api/lock').catch(() => null);
    const sent = send();
    const earlier = unlocking;
    const answer = earlier ? Promise.all([sent, earlier])
        .then(() => (Date.now() - pressedAt > TOO_LATE_AFTER ? NOT_SENT : send())) : sent;
    // Whatever is pressed next waits for it.
    queue = Promise.all([queue, answer]);
    const reply = await answer;
    pending--;

    // Only the newest press has anything to tell.
    if (press === lockPresses && reply === NOT_SENT) {
        lockInDoubt = true;
    } else if (press === lockPresses) {
        const partly = earlier !== null && (await sent)?.ok;
        report(reply, { key: 'lock', name: 'LOCK NOW', noAnswer: LOCK_NO_ANSWER, partly });
    }
    if (!pending && view !== 'pin') await refresh();
    signOutNote = '';
    if (--locksOnTheirWay === 0) setBusy($('lock'), false);
}

/** Messages must stay short, and an app may be called anything. */
const brief = name => (name.length > 24 ? `${name.slice(0, 23)}…` : name);

function report(reply, { key, name, refused, done, noAnswer, partly = false }) {
    if (reply === null) {
        if (key === 'pin') pinInDoubt = true;
        fail(key, noAnswer ?? `${brief(name)}: ${NO_ANSWER}`, { unanswered: true });
    } else if (reply.ok) {
        if (key === 'pin') pinInDoubt = false;
        clearFailure(key);
        if (done) setNews(done);
    } else if (reply.status === 401) {
        signOutNote = partly ? '' : 'Nothing was changed.';
        // A wrong PIN and a lost session look the same here. Reading the state tells which it was.
        if (refused) fail(key, refused);
        else showSignIn();
    } else if (reply.data?.pausedUntil) {
        fail(key, pausedText(reply.data));
    } else {
        fail(key, `${brief(name)}: ${reply.data?.error ?? FAILED}`);
    }
}

// ---- Messages at the bottom of the window ----

const GOOD_NEWS_FOR = 6000;

// What failed, by action, newest last. Each stays until dismissed or until that action works.
const failures = new Map();
const failureBoxes = new Map();
let newsTimer = 0;

function failureBox(key, text, more) {
    const box = make('div', { className: key === 'lock' ? 'not-locked' : '' },
        make('p', {}, text, ...(more ? [' ', make('span', {}, `(+${more} more)`)] : [])));
    if (key !== 'offline') {
        const shownAt = performance.now();
        box.append(make('button', {
            type: 'button',
            // It may have come up under a finger that was after something else.
            onclick: () => { if (performance.now() - shownAt >= STRAY_FOR) clearFailure(key); },
        }, 'OK'));
    }
    return box;
}

/**
 * Shows a failed lock, and one line for everything else: that the PC can't be reached, or the newest failure.
 * They must stay this short, as nothing may cover the status or LOCK NOW on a small phone.
 * @param again Which failure to put in a new box even if it says the same, so that it is announced again.
 */
function showFailures(again = null) {
    const others = [...failures.keys()].filter(key => key !== 'lock').reverse();
    const rows = failures.has('lock') ? [['lock', failures.get('lock').text, 0]] : [];
    // The PIN screen says it itself.
    if (offline && view !== 'pin') rows.push(['offline', UNREACHABLE, others.length]);
    else if (others.length) rows.push([others[0], failures.get(others[0]).text, others.length - 1]);

    const kept = new Map(failureBoxes);
    failureBoxes.clear();
    for (const [key, text, more] of rows) {
        const old = kept.get(key);
        const row = old?.text === text && old.more === more && key !== again ? old
            : { text, more, box: failureBox(key, text, more) };
        failureBoxes.set(key, row);
        if (row === old) kept.delete(key);
    }
    for (const { box } of kept.values()) box.remove();
    for (const [key, { box }] of failureBoxes)
        if (!box.isConnected)
            if (key === 'lock') $('notice').prepend(box);
            else $('notice').append(box);
}

function fail(key, text, { unanswered = false } = {}) {
    failures.delete(key);
    failures.set(key, { text, unanswered });
    showFailures(key);
}

function clearFailure(key) {
    if (failures.delete(key)) showFailures();
}

function setNews(text) {
    clearTimeout(newsTimer);
    if (text) newsTimer = setTimeout(() => setNews(''), GOOD_NEWS_FOR);
    $('news').replaceChildren(...(text ? [make('p', {}, text)] : []));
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

function inZone(moment, timeZone = state?.timeZone) {
    const options = {
        year: 'numeric', month: 'numeric', day: 'numeric', hour: 'numeric', minute: 'numeric', hourCycle: 'h23',
    };
    let format;
    try {
        format = new Intl.DateTimeFormat('en-GB', { ...options, timeZone });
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
function when(moment, now = state?.now ?? Date.now(), timeZone = state?.timeZone) {
    const { hour, minute, date } = inZone(moment, timeZone);
    const time = clock(hour, minute) + half(hour);
    const days = Math.round((date - inZone(now, timeZone).date) / 86_400_000);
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

const pausedText = ({ pausedUntil, now, timeZone }) =>
    `Too many wrong PINs. Try again at ${when(pausedUntil, now, timeZone)}.`;

/** Whether a weekly break is on at a moment. */
function isInBreak(moment, breaks) {
    const { hour, minute, date } = inZone(moment);
    const DAY = 24 * 60;
    const minutes = time => Number(time.slice(0, 2)) * 60 + Number(time.slice(3));
    const at = ((date.getUTCDay() + 6) % 7) * DAY + hour * 60 + minute;
    return breaks.some(({ day, start, end }) => {
        const length = (minutes(end) - minutes(start) + DAY) % DAY;
        const since = (at - DAYS.indexOf(day) * DAY - minutes(start) + 7 * DAY) % (7 * DAY);
        return since < length;
    });
}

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
        : next === until ? 'The next break starts then.'
        : isInBreak(until, s.breaks) ? 'The break continues after that, so the PC locks again.'
        : !next ? 'No breaks are set.'
        : next < until ? `The break at ${when(s.nextBreak)} will not lock it before then.`
        : `Next break: ${when(s.nextBreak)}.`;
    return [`Unlocked until ${when(s.unlockUntil)}`, timer && after !== timer ? `${timer}\n${after}` : after];
}

function setView(next) {
    view = next;
    showFailures();
    $('status').hidden = view === 'pin';
    $('sign-in').hidden = view !== 'pin';
    $('lock-controls').hidden = $('other-controls').hidden = view !== 'control';
    document.querySelector('main').toggleAttribute('data-signed-in', view === 'control');
}

let focusedBefore = null;

/** While the state is old, only locking is safe to offer. */
function setAvailable(next) {
    if (offline === next.offline && checking === next.checking) return;
    ({ offline, checking } = next);
    const stopped = offline || checking;
    if (stopped) focusedBefore ??= document.activeElement;
    if (offline) closeQuestion();
    $('lock-controls').disabled = $('sign-in-button').disabled = offline;
    $('other-controls').disabled = stopped;
    if (!stopped) {
        // A disabled button loses the focus.
        if (document.activeElement === document.body && focusedBefore) refocus(focusedBefore);
        focusedBefore = null;
    }
    showFailures();
}

function hideOldNews() {
    if (view !== 'control' || offline || checking || Date.now() - heardAt <= OLD_NEWS_AFTER) return;
    setAvailable({ offline: false, checking: true });
    setText($('link'), '');
    $('pc').dataset.look = 'waiting';
    setText($('headline'), 'Checking the PC…');
    setText($('detail'), '');
    showLockNow();
}

function showUnreachable() {
    setAvailable({ offline: true, checking: false });
    setText($('link'), 'Not connected');
    if (view === 'pin') {
        setText($('pin-message'), UNREACHABLE);
        return;
    }
    $('pc').dataset.look = 'waiting';
    setText($('headline'), 'No answer');
    setText($('detail'), 'This page keeps trying.');
}

let signOutNote = '';       // What to add if the action now being answered finds the session gone.
let pinInDoubt = false;     // A PIN change was sent but never answered.

function showSignIn() {
    const wasIn = view === 'control';
    stopPolling();
    setAvailable({ offline: false, checking: false });
    setText($('link'), '');
    if (view === 'pin') {
        if ($('pin-message').textContent === UNREACHABLE) setText($('pin-message'), pinInDoubt ? PIN_IN_DOUBT : '');
        return;
    }
    closeQuestion();
    setNews('');
    clearFailure('pin');
    setView('pin');
    $('pc').dataset.look = 'pin';
    $('pin').value = '';
    setText($('pin-message'), pinInDoubt ? PIN_IN_DOUBT
        : wasIn ? `Sign in again to carry on. ${signOutNote}`.trim() : '');
    $('pin').focus();
}

let movedAt = -Infinity;    // When the lock and unlock buttons last changed places.

function show(next) {
    if (view === 'control' && (checking || state?.locked !== next.locked)) movedAt = performance.now();
    const focused = document.activeElement;
    const arriving = view !== 'control';
    state = next;
    heardAt = Date.now();
    setView('control');
    setAvailable({ offline: false, checking: false });
    // The answer to LOCK NOW was lost, but the PC did get it.
    if (failures.get('lock')?.unanswered && state.reason === 'lockNow') clearFailure('lock');
    if (lockInDoubt) {
        lockInDoubt = false;
        if (state.locked) clearFailure('lock');
        else fail('lock', LOCK_NO_ANSWER);
    }
    setText($('link'), 'Online');

    const [headline, detail] = describe(state);
    $('pc').dataset.look = state.locked ? 'locked' : 'open';
    setText($('headline'), headline);
    setText($('detail'), detail);
    showLockControls();
    showInternetAndApps();
    showBreaks();
    setText($('version'), `Version ${state.version}`);
    if (arriving) restoreDraft();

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
        pinInDoubt = false;
        await refresh();
        if (view === 'pin' && !offline)
            setText($('pin-message'), 'This browser did not keep the sign-in. Allow cookies for this page.');
    } else {
        setText($('pin-message'), reply.data?.pausedUntil ? pausedText(reply.data)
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

/** LOCK NOW alone, where it is when the PC is open. */
function showLockNow() {
    $('lock-controls').removeAttribute('data-locked');
    $('timer-box').after($('unlock-box'));
    $('timer-box').hidden = $('unlock-box').hidden = true;
    $('lock-box').hidden = false;
    $('lock').classList.add('lock');
    setLabel($('lock'), 'LOCK NOW');
}

function showLockControls() {
    const { locked, reason, timerAt, nextBreak } = state;
    $('lock-controls').toggleAttribute('data-locked', locked);
    if (locked && $('lock-box').previousElementSibling !== $('unlock-box')) $('lock-box').before($('unlock-box'));
    if (!locked && $('timer-box').nextElementSibling !== $('unlock-box')) $('timer-box').after($('unlock-box'));

    // Locking again only makes a difference if the PC would otherwise open by itself.
    $('lock-box').hidden = locked && reason !== 'break' && reason !== 'away';
    $('lock').classList.toggle('lock', !locked);
    setLabel($('lock'), locked ? 'Keep locked until I unlock it' : 'LOCK NOW');

    $('unlock-box').hidden = false;
    setText($('unlock-title'), locked ? 'Unlock for' : 'Keep unlocked, even in a break');
    setLabel($('unlock-next'), nextBreak ? `Until next break\n${when(nextBreak)}` : '24 hours');

    $('timer-box').hidden = locked && (reason === 'timer' || !timerAt);
    $('timer-times').hidden = locked;
    setText($('timer-title'), locked ? 'Timer' : 'Lock in');
    $('timer-set').hidden = !timerAt;
    if (timerAt) setText($('timer-text'), `Locks at ${when(timerAt)}`);
}

/**
 * Whether a tap may be the second of two on a button that is no longer there. Only for buttons that
 * unlock or set the timer: a tap on a lock button always counts.
 */
const mayBeStray = () => performance.now() - Math.max(movedAt, lockPressedAt) < STRAY_FOR;

$('lock').addEventListener('click', lock);
for (const button of $('unlock-box').querySelectorAll('button'))
    button.addEventListener('click', () => {
        if (mayBeStray()) return;
        const minutes = button.dataset.minutes ? Number(button.dataset.minutes) : null;
        act(button, {
            key: 'unlock',
            name: 'Unlock',
            yields: true,
            work: () => {
                lockInDoubt = false;
                const answer = request('POST', '/api/unlock', { minutes });
                const settled = answer.catch(() => {}).then(() => {
                    if (unlocking === settled) unlocking = null;
                });
                unlocking = settled;
                return answer;
            },
        });
    });
for (const button of $('timer-times').querySelectorAll('button'))
    button.addEventListener('click', () => {
        if (mayBeStray()) return;
        const minutes = Number(button.dataset.minutes);
        act(button, {
            key: 'timer', name: 'Timer', yields: true, work: () => request('POST', '/api/timer', { minutes }),
        });
    });
$('timer-cancel').addEventListener('click', () => {
    if (mayBeStray()) return;
    act($('timer-cancel'), {
        key: 'timer', name: 'Cancel timer', yields: true, work: () => request('DELETE', '/api/timer'),
    });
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
    const remove = make('button', { type: 'button', className: 'remove' }, 'Remove');
    const path = `/api/apps/${encodeURIComponent(app.id)}`;
    const row = { element: make('li', {}, make('div', { className: 'what' }, name, word), toggle, remove), app };

    row.show = () => {
        setText(name, row.app.name);
        remove.setAttribute('aria-label', `Remove ${row.app.name}`);
        showSwitch(toggle, word, !row.app.blocked, ['Allowed', 'Blocked']);
    };
    toggle.addEventListener('click', () => {
        const blocked = !row.app.blocked;
        act(toggle, {
            key: `app-${app.id}`, name: row.app.name, work: () => request('PUT', path, { blocked }),
        });
    });
    remove.addEventListener('click', async () => {
        const sure = await ask({
            title: `Remove ${row.app.name}?`,
            text: 'It leaves this list and is no longer blocked.',
            yes: 'Remove',
            no: 'Keep it',
        });
        if (!sure) return;
        const { applied } = await act(remove, {
            key: `remove-${app.id}`, name: `Remove ${row.app.name}`, work: () => request('DELETE', path),
        });
        if (applied && view === 'control') $('add-open').focus();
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
    act($('internet'), { key: 'internet', name: 'Internet', work: () => request('PUT', '/api/internet', { on }) });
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

let filledName = '';    // The app name that came from the list, not from the parent.

function clearAddError() {
    $('add-error').textContent = '';
    $('app-process').removeAttribute('aria-invalid');
    markChosen();
}

async function openAdd() {
    openPanel($('add-open'), $('add'), true);
    $('add').reset();
    filledName = '';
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
            $('app-name').value = filledName = name;
            clearAddError();
        },
    }, name))));
    markChosen();
}

$('add-open').addEventListener('click', openAdd);
$('add-cancel').addEventListener('click', () => openPanel($('add-open'), $('add'), false));
$('app-process').addEventListener('input', () => {
    clearAddError();
    // It named the app chosen before.
    if (filledName && $('app-name').value === filledName) $('app-name').value = '';
    filledName = '';
});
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
    const { applied } = await act($('add-save'), {
        key: 'add',
        name: 'Add an app',
        work: () => request('POST', '/api/apps', { name, processName }),
        done: 'The app is now blocked.',
    });
    if (applied) openPanel($('add-open'), $('add'), false);
    // Not a field: a phone's keyboard would cover the message.
    else if (view === 'control') $('add-save').focus({ preventScroll: true });
});

// ---- Breaks ----

const byTime = (a, b) => (a.start + a.end < b.start + b.end ? -1 : a.start + a.end > b.start + b.end ? 1 : 0);
const breaksOn = (breaks, day) => breaks.filter(b => b.day === day).sort(byTime)
    .map(({ start, end }) => ({ start, end }));
/** The breaks on each of some days. */
const breaksByDay = (breaks, days) => Object.fromEntries(days.map(day => [day, breaksOn(breaks, day)]));
const same = (a, b) => JSON.stringify(a) === JSON.stringify(b);

const dayRows = new Map(DAYS.map(day => {
    const text = make('p');
    const edit = make('button', { type: 'button', 'aria-label': `Edit ${day}`, onclick: () => openEditor(day) }, 'Edit');
    const element = make('li', {}, make('div', { className: 'day' }, make('h3', {}, day), text, edit));
    $('days').append(element);
    return [day, { element, text, edit }];
}));

/**
 * The day being edited. Polls never touch its rows.
 * before: its breaks when editing started, and those of each day to copy to when it was ticked, by day.
 * warnedOf: the same, when last told that another device changed them.
 * saving: a save is on its way. unanswered: what was sent in a save that got no answer, as { days, breaks }.
 */
let draft = null;

const draftBreaks = () => draft.rows.map(row => ({ start: row.start.value, end: row.end.value }));
const copyDays = () => [...$('copy-days').querySelectorAll('input:checked')].map(box => box.value);
const editedDays = () => [draft.day, ...copyDays()];
const isEdited = () => draft !== null && (!same(draftBreaks(), draft.before[draft.day]) || copyDays().length > 0);

function showBreaks() {
    for (const [day, row] of dayRows) {
        const breaks = breaksOn(state.breaks, day);
        setText(row.text, breaks.length ? breaks.map(range).join(', ') : 'No breaks');
        row.text.classList.toggle('none', !breaks.length);
    }
    if (!draft || draft.saving || closeIfSaved()) return;

    const now = breaksOn(state.breaks, draft.day);
    if (!same(now, draft.before[draft.day]) && !isEdited()) fillEditor(now);
    showChange();
}

function showChange() {
    if (changedSince(state.breaks, draft.before)) warnOfChange(state.breaks);
    else setText($('editor-changed'), '');
}

/** Whether any day that would be saved has other breaks than these. */
const changedSince = (breaks, known) => editedDays().some(day => !same(breaksOn(breaks, day), known[day]));

function warnOfChange(breaks) {
    draft.warnedOf = breaksByDay(breaks, editedDays());
    setText($('editor-changed'),
        'These breaks were changed on another device. Saving replaces them with the ones here.');
}

/** A save that got no answer may still have reached the PC. If its breaks are the ones sent, it did. */
function closeIfSaved() {
    const sent = draft.unanswered;
    if (!sent || !same(draftBreaks().sort(byTime), sent.breaks) || !same(copyDays(), sent.days.slice(1))
        || !sent.days.every(day => same(breaksOn(state.breaks, day), sent.breaks))) return false;
    clearFailure('breaks');
    setNews('Breaks saved.');
    closeEditor();
    return true;
}

// An iPhone may close the page without asking, so unsaved breaks are also kept until this tab is closed.
const DRAFT = 'kidspc-breaks-draft';

function keepDraft() {
    try {
        if (isEdited()) {
            const { day, before } = draft;
            sessionStorage.setItem(DRAFT, JSON.stringify({ day, before, breaks: draftBreaks(), copy: copyDays() }));
        } else {
            sessionStorage.removeItem(DRAFT);
        }
    } catch {
        // Storage may be turned off. The warning before leaving still works.
    }
}

function restoreDraft() {
    if (draft) return;
    let kept = null;
    try {
        kept = JSON.parse(sessionStorage.getItem(DRAFT));
    } catch {
        // Nothing usable was kept.
    }
    if (!kept || !dayRows.has(kept.day)) return;
    startEditor(kept.day, kept.breaks);
    draft.before = kept.before;
    for (const box of $('copy-days').querySelectorAll('input')) box.checked = kept.copy.includes(box.value);
    // If it was saved after all, there is nothing to restore.
    draft.unanswered = { days: editedDays(), breaks: draftBreaks().sort(byTime) };
    if (closeIfSaved()) return;
    $('editor-restored').hidden = false;
    setNews(`Your unsaved breaks for ${kept.day} are still here.`);
    showBreaks();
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
                keepDraft();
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
    draft.before[draft.day] = breaks;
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

function startEditor(day, breaks) {
    draft = { day, before: {}, rows: [], warnedOf: {}, saving: false, unanswered: null };
    $('editor-title').textContent = `Breaks on ${day}`;
    $('editor-changed').textContent = '';
    $('editor-restored').hidden = true;
    $('copy-days').replaceChildren(...DAYS.filter(other => other !== day).map(other =>
        make('label', {}, make('input', { type: 'checkbox', value: other }), other)));
    fillEditor(breaks);

    const row = dayRows.get(day);
    row.element.append($('editor'));
    row.edit.hidden = true;
    $('editor').hidden = false;
}

async function openEditor(day) {
    if (draft?.saving || (isEdited() && !await discard())) return;
    closeEditor();
    startEditor(day, breaksOn(state.breaks, day));
    (draft.rows[0]?.start ?? $('editor-add')).focus({ preventScroll: true });
    $('editor').scrollIntoView({ block: 'nearest' });
}

function closeEditor() {
    if (!draft) return;
    const { edit } = dayRows.get(draft.day);
    draft = null;
    keepDraft();
    $('editor').hidden = true;
    edit.hidden = false;
    if (view === 'control') edit.focus({ preventScroll: true });
}

$('copy-days').addEventListener('input', ({ target }) => {
    // What the page shows for that day now is what the parent agrees to replace.
    if (target.checked) draft.before[target.value] = breaksOn(state.breaks, target.value);
    else delete draft.before[target.value];
    showChange();
});
// Typing a time and ticking a day both end up here.
$('editor').addEventListener('input', keepDraft);
$('editor-add').addEventListener('click', () => {
    addBreak({ start: '', end: '' }).start.focus();
    keepDraft();
});
$('editor-cancel').addEventListener('click', async () => {
    if (isEdited() && !await discard()) return;
    setNews('');
    closeEditor();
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

    const days = editedDays();
    const breaks = draftBreaks().sort(byTime);
    const editing = draft;
    draft.saving = true;
    draft.unanswered = null;
    $('editor').inert = true;
    let stopped = false;
    const { applied, answered } = await act($('editor-save'), {
        key: 'breaks',
        name: 'Breaks',
        done: 'Breaks saved.',
        work: async () => {
            // All the days are sent together, so start from what the other days are now.
            const now = await request('GET', '/api/state');
            if (!now.ok) return now;
            const { breaks: there } = now.data;
            if (changedSince(there, editing.before) && changedSince(there, editing.warnedOf)) {
                stopped = true;
                warnOfChange(there);
                return NOT_SENT;
            }
            const all = [...there.filter(b => !days.includes(b.day)),
                ...days.flatMap(day => breaks.map(b => ({ day, ...b })))];
            all.sort((a, b) => DAYS.indexOf(a.day) - DAYS.indexOf(b.day) || byTime(a, b));
            return request('PUT', '/api/breaks', all);
        },
    });
    $('editor').inert = false;
    editing.saving = false;
    if (applied) {
        closeEditor();
        return;
    }
    if (!answered) editing.unanswered = { days, breaks };
    if (view !== 'control' || (!offline && closeIfSaved())) return;
    (stopped ? $('editor-changed') : $('editor-save')).focus({ preventScroll: !stopped });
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

    const { applied } = await act($('change-save'), {
        key: 'pin',
        name: 'Change PIN',
        work: () => request('PUT', '/api/pin', { current, next }),
        refused: 'The current PIN is wrong, so the PIN was not changed.',
        done: 'PIN changed.',
        noAnswer: PIN_NO_ANSWER,
    });
    if (applied) closeChange();
    else if (view === 'control') $('change-save').focus({ preventScroll: true });
});

refresh();
