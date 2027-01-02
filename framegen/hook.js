function (payload) {
    "use strict";
    // Runs in Discord's page. Watches the videos and sends the slow ones through the worker.
    // A video that needs neither new frames nor upscaling keeps Discord's own stream and is never touched.
    if (window.__rtxFramegen) return;
    window.__rtxFramegen = { set };
    const SLOW = 45, FAST = 50, MIN_HEIGHT = 360, MAX_ACTIVE = 2;
    let { options } = payload, epoch = 0;
    const realms = new WeakSet(), shown = new WeakMap(), sources = new WeakMap(), live = new Set();
    let worker = null, broken = false, nextId = 1;
    const bytes = text => Uint8Array.from(atob(text), c => c.charCodeAt(0));
    const report = extra => console.debug("[RTX FG] " + JSON.stringify({
        streams: [...live].filter(s => s.active).map(s => s.stats ?? {}), ...extra }));

    function getWorker() {
        if (worker || broken) return worker;
        const url = URL.createObjectURL(new Blob([payload.worker], { type: "text/javascript" }));
        worker = new Worker(url);
        URL.revokeObjectURL(url);
        worker.onmessage = ({ data }) => {
            if (data.error) return fail(data.error);
            const source = [...live].find(s => s.id === data.id);
            if (!source?.active) return;
            // The plain stream stays on screen until the first new frame is ready.
            if (data.first) { source.visible = true; return source.show(source.output); }
            source.stats = data.stats;
            source.updateUpscale();
            if (data.stats.fast && !source.upscale) source.leave();
            report();
        };
        worker.onerror = e => fail(e.message);
        const { worker: _, ...init } = payload;
        if (options.framegen) Object.assign(init, { wasm: bytes(init.wasm), weights: bytes(init.weights) });
        worker.postMessage({ type: "init", ...init }, options.framegen ? [init.wasm.buffer, init.weights.buffer] : []);
        payload = null;
        return worker;
    }

    // Any failure puts every video back on Discord's own stream.
    function fail(error) {
        broken = true;
        for (const source of live) source.leave();
        worker?.terminate();
        worker = null;
        report({ error: String(error) });
    }

    // New settings from the program. Everything stops and starts again with them.
    function set(next) {
        epoch++;
        for (const source of live) source.leave(false);
        worker?.terminate();
        worker = null;
        broken = false;
        payload = next;
        options = next.options;
        report();
        for (const source of live) source.watch().catch(() => {});
    }

    class Source {
        constructor(stream) {
            this.stream = stream;
            this.id = nextId++;
            this.elements = new Set();
            this.active = this.visible = false;
        }
        attach(element) {
            this.elements.add(element);
            if (!live.has(this)) { live.add(this); this.watch().catch(() => {}); }
            return this.visible ? this.output : this.stream;
        }
        detach(element) {
            this.elements.delete(element);
            if (this.elements.size) return;
            setTimeout(() => {
                if (this.elements.size) return;
                this.leave(false);
                this.reader?.cancel().catch(() => {});
                live.delete(this);
            }, 500);
        }
        // Upscaling only makes sense where the video is shown clearly larger than it is.
        wantsUpscale(width) {
            if (!options.upscale || width > 1920) return false;
            return [...this.elements].some(e => e.isConnected && e.clientWidth * (e.ownerDocument.defaultView?.devicePixelRatio ?? 1) > width * 1.15);
        }
        updateUpscale() {
            const wanted = this.wantsUpscale(this.stats.width || this.width);
            if (wanted === this.upscale) return;
            this.upscale = wanted;
            worker?.postMessage({ type: "upscale", id: this.id, on: wanted });
        }
        // Measures the frame rate without touching the picture.
        async watch() {
            if (!options.framegen && !options.upscale) return;
            const mine = epoch;
            const track = this.stream.getVideoTracks()[0]?.clone();
            if (!track) return;
            this.reader?.cancel().catch(() => {});
            const reader = this.reader = new MediaStreamTrackProcessor({ track }).readable.getReader();
            const gaps = [], arrivals = [];
            let last = null, lastArrival = 0;
            while (live.has(this) && !this.active && !broken && mine === epoch) {
                const { value: frame, done } = await reader.read();
                if (done) break;
                const time = frame.timestamp, height = frame.displayHeight;
                this.width = frame.displayWidth;
                frame.close();
                const now = performance.now();
                if (last !== null && time > last) { gaps.push((time - last) / 1000); arrivals.push(now - lastArrival); }
                last = time;
                lastArrival = now;
                if (gaps.length < 40) continue;
                const sum = list => list.reduce((a, b) => a + b, 0), ratio = sum(arrivals) / sum(gaps);
                // Discord counts time in 1/90000 s where a browser expects microseconds.
                this.unit = ratio > 5 ? 1000 / 90 : 1;
                const fps = 1000 / (gaps.sort((a, b) => a - b)[20] * this.unit);
                gaps.length = arrivals.length = 0;
                this.upscale = this.wantsUpscale(this.width);
                const slow = options.framegen && fps > 14 && fps < SLOW;
                if ((slow || this.upscale) && height >= MIN_HEIGHT && [...live].filter(s => s.active).length < MAX_ACTIVE) this.enter();
            }
            reader.cancel().catch(() => {});
            track.stop();
        }
        enter() {
            const target = getWorker();
            if (!target) return;
            this.track = this.stream.getVideoTracks()[0].clone();
            const generator = this.generator = new MediaStreamTrackGenerator({ kind: "video" });
            const readable = new MediaStreamTrackProcessor({ track: this.track }).readable, writable = generator.writable;
            target.postMessage({ type: "start", id: this.id, readable, writable, fast: FAST, unit: this.unit, upscale: this.upscale }, [readable, writable]);
            this.output = new MediaStream([generator]);
            this.active = true;
        }
        leave(resume = true) {
            if (!this.active) return;
            this.active = false;
            if (this.visible) this.show(this.stream);
            this.visible = false;
            worker?.postMessage({ type: "stop", id: this.id });
            this.track.stop();
            this.generator.stop();
            this.stats = null;
            report();
            if (resume && live.has(this) && !broken) this.watch().catch(() => {});
        }
        show(stream) {
            for (const element of this.elements) {
                element.__rtxSet(stream);
                element.play().catch(() => {});
            }
        }
    }

    function hookRealm(realm) {
        const proto = realm.HTMLMediaElement?.prototype;
        if (!proto || realms.has(proto)) return;
        const native = Object.getOwnPropertyDescriptor(proto, "srcObject");
        if (!native?.configurable) return;
        realms.add(proto);
        Object.defineProperty(proto, "__rtxSet", { value(stream) { native.set.call(this, stream); } });
        Object.defineProperty(proto, "srcObject", {
            ...native,
            get() { return shown.get(this) ?? native.get.call(this); },
            set(stream) {
                const old = shown.get(this);
                if (old) { sources.get(old)?.detach(this); shown.delete(this); }
                if (broken || !stream?.getVideoTracks?.().length) return native.set.call(this, stream);
                if (!sources.has(stream)) sources.set(stream, new Source(stream));
                shown.set(this, stream);
                native.set.call(this, sources.get(stream).attach(this));
            }
        });
    }

    hookRealm(window);
    // Popped out streams live in windows of their own.
    const open = window.open;
    window.open = function () {
        const child = open.apply(this, arguments);
        let tries = 40;
        const timer = child && setInterval(() => {
            try { hookRealm(child); } catch { tries = 0; }
            if (--tries <= 0 || child.closed) clearInterval(timer);
        }, 50);
        return child;
    };
    report();
};
