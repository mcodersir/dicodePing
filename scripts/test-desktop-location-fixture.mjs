import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import vm from "node:vm";

const source = readFileSync(new URL("../apps/desktop/v2rayN.Desktop/Views/LocationSimulationWindow.cs", import.meta.url), "utf8");
const fixture = source.match(/<script>([\s\S]*?)<\/script>/)?.[1];
assert.ok(fixture, "expected the location fixture script");
assert.match(source, /default-src 'none'/, "test page must stay offline");

function run(point, language) {
    const navigator = {};
    const heading = {};
    const output = { dataset: {} };
    const pending = new Map();
    let next = 0;
    const context = {
        navigator,
        document: { documentElement: { lang: language }, getElementById: (id) => id === "heading" ? heading : output },
        setTimeout: (callback) => (pending.set(++next, callback), next),
        clearTimeout: (id) => pending.delete(id),
    };
    vm.runInNewContext(fixture.replace("__POINT__", JSON.stringify(point)), context);
    const drain = () => {
        for (const [id, callback] of pending) {
            pending.delete(id);
            callback();
        }
    };
    return { navigator, output, context, drain };
}

const active = run({ Latitude: 35.6892, Longitude: 51.389, Accuracy: 20 }, "en");
assert.deepEqual(active.output.dataset, {}, "position callbacks must be asynchronous");
active.drain();
assert.deepEqual(active.output.dataset, { latitude: 35.6892, longitude: 51.389, accuracy: 20 });
let calls = 0;
const stoppedWatch = active.navigator.geolocation.watchPosition(() => calls++);
active.navigator.geolocation.clearWatch(stoppedWatch);
active.drain();
assert.equal(calls, 0, "cleared watch must not deliver");
active.navigator.geolocation.watchPosition(({ coords }) => {
    assert.equal(coords.longitude, 51.389);
    calls++;
});
active.drain();
assert.equal(calls, 1);

const cleared = run(null, "fa");
cleared.drain();
assert.equal(cleared.output.dataset.error, 2, "cleared location must be unavailable");
assert.equal(cleared.context.document.documentElement.dir, "rtl");
console.log("PASS desktop offline geolocation fixture: position, cleared position, watch cleanup, Persian direction");
