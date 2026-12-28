// Runs the real app.js over the real index.html in Node, with just enough of a browser, a clock the test
// moves and a PC whose answers the test gives. There is no layout: everything not hidden counts as shown.
import { readFile } from 'node:fs/promises';
import { mock } from 'node:test';

const files = new URL('../../src/KidsPc.Web/wwwroot/', import.meta.url);
const html = await readFile(new URL('index.html', files), 'utf8');
const script = await readFile(new URL('app.js', files), 'utf8');

const camel = name => name.replace(/-(\w)/g, (_, letter) => letter.toUpperCase());

class FakeElement {
    constructor(tag) {
        this.tag = tag;
        this.nodes = [];
        this.parent = null;
        this.attributes = new Map();
        this.dataset = {};
        this.listeners = new Map();
        Object.assign(this, {
            id: '', className: '', type: '', value: '', checked: false, hidden: false, disabled: false,
            readOnly: false, required: false, inert: false, open: false, returnValue: '', onclick: null,
            oninput: null, htmlFor: '',
        });
        const names = () => new Set(this.className.split(' ').filter(Boolean));
        this.classList = {
            toggle: (name, on) => {
                const all = names();
                if (on ?? !all.has(name)) all.add(name);
                else all.delete(name);
                this.className = [...all].join(' ');
            },
            add: name => this.classList.toggle(name, true),
            contains: name => names().has(name),
        };
    }

    setAttribute(name, value) {
        if (name.startsWith('data-')) this.dataset[camel(name.slice(5))] = String(value);
        else if (name === 'class') this.className = value;
        else if (['id', 'type', 'value'].includes(name)) this[name] = value;
        else if (['hidden', 'disabled'].includes(name)) this[name] = true;
        this.attributes.set(name, String(value));
    }
    getAttribute(name) { return this.attributes.get(name) ?? null; }
    hasAttribute(name) { return this.attributes.has(name); }
    removeAttribute(name) { this.attributes.delete(name); }
    toggleAttribute(name, on) { if (on) this.setAttribute(name, ''); else this.removeAttribute(name); }

    get children() { return this.nodes.filter(node => node instanceof FakeElement); }
    get firstElementChild() { return this.children[0] ?? null; }
    get previousElementSibling() { return this.parent?.children[this.parent.children.indexOf(this) - 1] ?? null; }
    get nextElementSibling() { return this.parent?.children[this.parent.children.indexOf(this) + 1] ?? null; }
    get textContent() { return this.nodes.map(n => (n instanceof FakeElement ? n.textContent : n)).join(''); }
    set textContent(text) { this.replaceChildren(...(text ? [text] : [])); }

    insert(index, added) {
        for (const node of added)
            if (node instanceof FakeElement) {
                node.remove();
                node.parent = this;
            }
        this.nodes.splice(index, 0, ...added);
    }
    prepend(...added) { this.insert(0, added); }
    append(...added) { this.insert(this.nodes.length, added); }
    replaceChildren(...added) {
        for (const child of this.children) child.remove();
        this.nodes = [];
        this.append(...added);
    }
    remove() {
        if (!this.parent) return;
        this.parent.nodes.splice(this.parent.nodes.indexOf(this), 1);
        this.parent = null;
    }
    before(node) { node.remove(); this.parent.insert(this.parent.nodes.indexOf(this), [node]); }
    after(node) { node.remove(); this.parent.insert(this.parent.nodes.indexOf(this) + 1, [node]); }

    *all() {
        for (const child of this.children) {
            yield child;
            yield* child.all();
        }
    }
    querySelectorAll(selector) {
        const [tag, checked] = selector.split(':');
        return [...this.all()].filter(e => e.tag === tag && (!checked || e.checked));
    }
    querySelector(selector) { return this.querySelectorAll(selector)[0] ?? null; }

    up(test) { return test(this) || (this.parent?.up(test) ?? false); }
    get isConnected() { return this.up(e => e === document.body); }
    getClientRects() { return this.isConnected && !this.up(e => e.hidden) ? [{}] : []; }
    getBoundingClientRect() { return { top: 0, bottom: 1 }; }
    scrollIntoView() {}
    focus() { document.activeElement = this; }
    select() { this.focus(); }

    addEventListener(name, listener) {
        this.listeners.set(name, [...(this.listeners.get(name) ?? []), listener]);
    }
    /** Only input goes up to the elements around it, as nothing else is listened for there. */
    send(name, event = { target: this, preventDefault() {} }) {
        this[`on${name}`]?.(event);
        for (const listener of this.listeners.get(name) ?? []) listener(event);
        if (name === 'input') this.parent?.send(name, event);
    }
    enter(value) {
        this.value = value;
        this.send('input');
    }
    reset() { for (const input of this.querySelectorAll('input')) input.value = ''; }
    showModal() { this.open = true; }
    close(value) {
        this.open = false;
        this.returnValue = value;
        this.send('close');
    }
    /** Does nothing on a button that cannot be pressed, and says whether it could be. */
    click() {
        if (!this.getClientRects().length || this.up(e => e.disabled || e.inert)) return false;
        this.send('click');
        if (this.type === 'checkbox') {
            this.checked = !this.checked;
            this.send('input');
        }
        const around = tag => { let e = this; while (e && e.tag !== tag) e = e.parent; return e; };
        if (this.type === 'submit') {
            if (around('dialog')) around('dialog').close(this.value);
            else around('form').send('submit');
        }
        return true;
    }
}

function parse(source) {
    const root = new FakeElement('root');
    let at = root;
    for (const [, comment, close, tag, attributes, text] of
        source.matchAll(/(<!.*?>)|<(\/?)([\w]+)((?:\s+[\w-]+(?:="[^"]*")?)*)\s*>|([^<]+)/gs)) {
        if (comment) continue;
        if (text !== undefined) {
            if (text.trim()) at.nodes.push(text.trim());
        } else if (close) {
            at = at.parent;
        } else {
            const element = new FakeElement(tag);
            for (const [, name, value] of attributes.matchAll(/([\w-]+)(?:="([^"]*)")?/g))
                element.setAttribute(name, value ?? '');
            at.append(element);
            if (!['meta', 'link', 'input'].includes(tag)) at = element;
        }
    }
    return root;
}

/** What the PC says when it is open and nothing is set. */
export const open = {
    locked: false, reason: 'none', until: null, unlockUntil: null, timerAt: null, nextBreak: null,
    internetOn: true, apps: [], breaks: [], timeZone: 'Asia/Kuala_Lumpur', version: '1.2.3',
};
export const lockedByYou = { ...open, locked: true, reason: 'lockNow' };

let loaded = 0;

/** Opens the page, signed in. Pass on `stored` to open it again in the same tab. */
export async function openPage(state = open, stored = new Map()) {
    mock.timers.reset();
    mock.timers.enable({ apis: ['setTimeout', 'Date'], now: Date.UTC(2026, 11, 28, 2) });

    const root = parse(html);
    const body = root.querySelector('body');
    const listeners = new Map();
    const find = id => [...body.all()].find(e => e.id === id) ?? null;
    globalThis.document = {
        body, activeElement: body, hidden: false,
        getElementById: find,
        querySelector: selector => body.querySelector(selector),
        createElement: tag => new FakeElement(tag),
        addEventListener: (name, listener) => listeners.set(name, listener),
    };
    globalThis.sessionStorage = {
        getItem: key => stored.get(key) ?? null,
        setItem: (key, value) => stored.set(key, value),
        removeItem: key => stored.delete(key),
    };
    globalThis.window = { addEventListener() {}, scrollBy() {} };
    globalThis.innerHeight = 667;
    Object.defineProperty(globalThis, 'performance', { value: { now: () => Date.now() }, configurable: true });

    // Requests in the order sent. The state is answered at once unless held; the rest wait for the test.
    const pc = { state, held: false, signedIn: true, requests: [] };
    globalThis.fetch = (path, { method, body }) => new Promise((resolve, reject) => {
        const answer = (status, data) => resolve({
            ok: status < 300, status, text: async () => (data ? JSON.stringify(data) : ''),
        });
        const name = `${method} ${path}`;
        if (name === 'GET /api/state' && !pc.signedIn) answer(401);
        else if (name === 'GET /api/state' && !pc.held) answer(200, { now: new Date().toISOString(), ...pc.state });
        else pc.requests.push({ name, body: body && JSON.parse(body), answer, lose: () => reject(new TypeError('No answer')) });
    });

    // A new address each time gives each test its own copy of the script.
    await import(`data:text/javascript,${encodeURIComponent(`${script}\n// ${++loaded}`)}`);
    const page = {
        pc,
        stored,
        find,
        text: id => find(id).textContent,
        shown: id => find(id).getClientRects().length > 0,
        press: id => find(id).click(),
        unlock: () => find('unlock-box').querySelector('button').click(),
        /** The buttons and boxes in an element, by what they say. */
        button: (id, words) => find(id).querySelectorAll('button').find(e => e.textContent === words),
        box: (id, words) => find(id).querySelectorAll('label').find(e => e.textContent === words).querySelector('input'),
        sent: () => pc.requests.map(request => request.name),
        /** Lets everything that can happen now happen. */
        settle: async () => { for (let i = 0; i < 20; i++) await new Promise(done => setImmediate(done)); },
        wait: async ms => { mock.timers.tick(ms); await page.settle(); },
        /** The phone suspends the page: time passes, but nothing in the page runs. */
        suspend: ms => mock.timers.setTime(Date.now() + ms),
        setHidden: async hidden => {
            document.hidden = hidden;
            listeners.get('visibilitychange')();
            await page.settle();
        },
    };
    await page.settle();
    return page;
}
