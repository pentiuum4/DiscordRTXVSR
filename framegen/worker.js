// Puts one generated frame between every two real ones and enlarges frames with a neural network, as switched on.
// Joined with engine/flyhigh_web.js and upscale/websr.js by main.js.
const SHADER = `
struct V { @builtin(position) position: vec4f, @location(0) uv: vec2f }
@vertex fn full(@builtin(vertex_index) i: u32) -> V {
    let q = vec2f(f32((i << 1u) & 2u), f32(i & 2u));
    return V(vec4f(q * 2. - 1., 0, 1), vec2f(q.x, 1. - q.y));
}
@group(0) @binding(0) var linear: sampler;
@group(0) @binding(1) var video: texture_external;
@group(0) @binding(1) var image: texture_2d<f32>;
@fragment fn fromVideo(v: V) -> @location(0) vec4f { return textureSampleBaseClampToEdge(video, linear, v.uv); }
@fragment fn fromImage(v: V) -> @location(0) vec4f { return vec4f(textureSampleLevel(image, linear, v.uv, 0).rgb, 1); }`;

// What the network runs on the GPU. Compiled in the background, because Discord's picture stands still
// while the GPU process compiles. A missing name only costs a short pause later.
const KERNELS = ("anchor_motion classify_move pack_maps plane_high_next keep_static_change_pin crosswind_grow vernier_solve " +
    "plane_high pack_maps_pick static_mask_bits plane_luma vernier_products binary avgpool unary fine_a " +
    "keep_static_near luma tex_in vernier_smooth maps_apply classify keep_static_lock contrail_cadence " +
    "tex_down_h contrail_gate sad anchor_edges skreduce gmatch tconv contrail_save contrail_feats fine_b " +
    "classify_exact pick_rows tex_down_v anchor_hold classify_sum convex pick_cols photo_stats tconv32 interp " +
    "anchor_raise anchor_spread keep_static_age_tex warp age_tiles chcopy render_tex classify_cells").split(" ");

// Least and most time set aside for making a frame, in ms.
const WORK = [6, 16];

// Keeps a game's interface in place. While the camera moves, a pixel that stayed the same for NEED frames in a
// row belongs to the interface and is copied from the real frames instead of the generated one.
const HUD_SHADER = `
const LIMIT = 20. / 255.; const SURE = 13. / 255.; const NEED = 12. / 255.;
@group(0) @binding(0) var before: texture_2d<f32>;
@group(0) @binding(1) var after: texture_2d<f32>;
@group(0) @binding(2) var ages: texture_2d<f32>;
@group(0) @binding(3) var generated: texture_2d<f32>;
@group(0) @binding(4) var<uniform> moving: vec4f;
@vertex fn full(@builtin(vertex_index) i: u32) -> @builtin(position) vec4f {
    return vec4f(vec2f(f32((i << 1u) & 2u), f32(i & 2u)) * 2. - 1., 0, 1);
}
fn change(p: vec2i) -> f32 {
    let d = abs(textureLoad(before, p, 0).rgb - textureLoad(after, p, 0).rgb);
    return max(d.r, max(d.g, d.b));
}
@fragment fn count(@builtin(position) at: vec4f) -> @location(0) vec4f {
    let p = vec2i(at.xy);
    let age = textureLoad(ages, p, 0).r;
    let d = change(p);
    // A little noise from the stream's compression only costs a part of the age.
    if (d <= LIMIT) { return vec4f(min(age + 1. / 255., 40. / 255.)); }
    return vec4f(select(0., age - 8. / 255., d <= LIMIT * 2.));
}
@fragment fn mixed(@builtin(position) at: vec4f) -> @location(0) vec4f {
    let p = vec2i(at.xy);
    var color = textureLoad(generated, p, 0).rgb;
    if (textureLoad(ages, p, 0).r >= NEED - .001) {
        let last = vec2i(textureDimensions(ages)) - 1;
        var still = 0;
        for (var y = -1; y < 2; y++) { for (var x = -1; x < 2; x++) {
            still += select(0, 1, textureLoad(ages, clamp(p + vec2i(x, y), vec2i(0), last), 0).r >= NEED - .001);
        } }
        if (still >= 4) {
            let real = (textureLoad(before, p, 0).rgb + textureLoad(after, p, 0).rgb) * .5;
            color = mix(color, real, clamp((LIMIT - change(p)) / (LIMIT - SURE), 0., 1.) * moving.x);
        }
    }
    return vec4f(color, 1);
}`;

let ready;
const streams = new Map();
const sleep = ms => new Promise(resolve => setTimeout(resolve, ms));

async function init({ options, wasm, weights, manifest, graph, networks }) {
    let engine = null, model = null, device;
    if (options.framegen) {
        await __wbg_init({ module_or_path: wasm });
        engine = await FhEngine.create({});
        device = engine.device();
    } else {
        device = await self.WebSR.initWebGPU();
        if (!device) throw new Error("WebGPU is not available");
    }
    device.lost.then(info => postMessage({ error: "GPU device lost: " + info.message }));
    if (engine) model = engine.loadModel(graph, manifest, weights);
    for (const name of engine ? KERNELS : []) {
        const kernel = engine.kernelSource(name);
        if (!kernel) continue;
        await device.createComputePipelineAsync({ layout: "auto",
            compute: { module: device.createShaderModule({ code: kernel.code }), entryPoint: kernel.entry } }).catch(() => {});
        engine.precompile([name]);
    }
    const module = device.createShaderModule({ code: SHADER });
    const hud = device.createShaderModule({ code: HUD_SHADER });
    const sampler = device.createSampler({ magFilter: "linear", minFilter: "linear" });
    const pipeline = (entryPoint, format) => device.createRenderPipeline({
        layout: "auto", vertex: { module, entryPoint: "full" }, fragment: { module, entryPoint, targets: [{ format }] } });
    const draw = (pipe, target, resource) => {
        const encoder = device.createCommandEncoder();
        const pass = encoder.beginRenderPass({ colorAttachments: [{ view: target.createView(), loadOp: "clear", storeOp: "store" }] });
        pass.setPipeline(pipe);
        pass.setBindGroup(0, device.createBindGroup({ layout: pipe.getBindGroupLayout(0),
            entries: [{ binding: 0, resource: sampler }, { binding: 1, resource }] }));
        pass.draw(3);
        pass.end();
        device.queue.submit([encoder.finish()]);
    };
    const hudPipeline = (entryPoint, format) => device.createRenderPipeline({
        layout: "auto", vertex: { module: hud, entryPoint: "full" }, fragment: { module: hud, entryPoint, targets: [{ format }] } });
    const drawHud = (pipe, target, resources) => {
        const encoder = device.createCommandEncoder();
        const pass = encoder.beginRenderPass({ colorAttachments: [{ view: target.createView(), loadOp: "clear", storeOp: "store" }] });
        pass.setPipeline(pipe);
        pass.setBindGroup(0, device.createBindGroup({ layout: pipe.getBindGroupLayout(0),
            entries: Object.entries(resources).map(([binding, resource]) => ({ binding: +binding, resource })) }));
        pass.draw(3);
        pass.end();
        device.queue.submit([encoder.finish()]);
    };
    return { engine, device, model, pipeline, draw, hudPipeline, drawHud, networks };
}

// Enlarges frames to twice their size. Takes the best of the networks that leaves the card enough time.
// WebSR's own destroy() would take the whole GPU device with it, so only its buffers are freed.
async function createUpscaler(device, networks, width, height, interval, store, draw) {
    const output = device.createTexture({ size: [width * 2, height * 2], format: navigator.gpu.getPreferredCanvasFormat(),
        usage: GPUTextureUsage.RENDER_ATTACHMENT | GPUTextureUsage.TEXTURE_BINDING | GPUTextureUsage.COPY_DST });
    const canvas = new OffscreenCanvas(width * 2, height * 2), context = canvas.getContext("webgpu");
    context.configure({ device, format: "bgra8unorm", alphaMode: "opaque" });
    const probe = new OffscreenCanvas(width, height);
    probe.getContext("2d").fillRect(0, 0, width, height);
    for (const [size, weights] of networks) {
        const sr = new self.WebSR({ network_name: "anime4k/cnn-2x-" + size, weights, gpu: device, tier: 3,
            canvas: new OffscreenCanvas(width * 2, height * 2), resolution: { width, height } });
        const test = async count => {
            const start = performance.now();
            for (let i = 0; i < count; i++) {
                const frame = new VideoFrame(probe, { timestamp: 0 });
                await sr.render(frame, { output });
                frame.close();
            }
            await device.queue.onSubmittedWorkDone();
            return (performance.now() - start) / count;
        };
        await test(2);
        const cost = await test(8);
        if (cost > interval * .35) { sr.context.cleanup(); continue; }
        return {
            size,
            async run(frame) {
                await sr.render(frame, { output });
                const timestamp = frame.timestamp;
                frame.close();
                draw(store, context.getCurrentTexture(), output.createView());
                return new VideoFrame(canvas, { timestamp, alpha: "discard" });
            },
            free() { sr.context.cleanup(); output.destroy(); }
        };
    }
    output.destroy();
    return null;
}

async function run({ id, readable, writable, fast, unit }, state) {
    const { engine, device, model, pipeline, draw, hudPipeline, drawHud, networks } = await ready;
    const reader = readable.getReader(), writer = writable.getWriter();
    const stats = { in: 0, out: 0, ms: 0, width: 0, height: 0, fast: false, slow: false, upscale: null };
    let upscaler = null, upscalerKey = "", sizes = networks, net = null, canvas, context, load, store, countStill, mixed, ages, moving, width = 0, height = 0;
    let previous = null, lastTime = 0, gap = 33, count = 0, made = 0, since = performance.now(), fastSince = 0, pausedUntil = 0, costs = [], rebuild = false, strikes = 0;
    let queue = Promise.resolve(), first = true;
    // Every frame has its place on an even timeline: its own time + base + delay. The delay is half of the
    // longest recent gap, because that is when the frame in the middle of it is due.
    let base = Infinity, delay = 17, longest = 33, jitter = 0, recent = [];
    const showAt = time => time + base + delay;
    // Frames leave in order, each at its own moment.
    const send = (frame, at) => {
        queue = queue.then(async () => {
            const wait = at - performance.now();
            if (wait > 1) await sleep(wait);
            if (!state.alive) return frame.close();
            made++;
            await writer.write(frame);
            if (first) { first = false; postMessage({ id, first: true }); }
        }).catch(() => { try { frame.close(); } catch {} });
    };
    const plain = pipeline("fromImage", "bgra8unorm");
    // The network is chosen again when the size or the pace changes.
    const finish = async frame => {
        if (!state.upscale) { stats.upscale = null; return frame; }
        const w = frame.displayWidth, h = frame.displayHeight, doubled = engine && 1000 / gap < fast;
        const key = [w, h, doubled || 1000 / gap > 45].join();
        if (key !== upscalerKey) { upscalerKey = key; sizes = networks; rebuild = true; }
        if (rebuild) {
            rebuild = false;
            upscaler?.free();
            upscaler = null;
            costs = [];
            strikes = -1;
            upscaler = await createUpscaler(device, sizes, w, h, doubled || 1000 / gap > 45 ? 1000 / 60 : gap, plain, draw);
        }
        stats.upscale = upscaler?.size ?? "none";
        return upscaler ? upscaler.run(frame) : frame;
    };
    const open = async (w, h) => {
        net?.free();
        // The precise search follows fast turns much better. Auto leaves it out on a card that has no time for it.
        net = engine.stream(model, { width: w, height: h, fastRender: true, linearT: true, staticProtection: true,
            preciseMotion: "auto", sourceFps: 30, factor: 2, vernier: true, blend: "soft" },
            { mode: "realtime", inputs: 4, outputs: 4 });
        net.warmUp();
        await net.settlePrecise();
        await device.queue.onSubmittedWorkDone();
        canvas = new OffscreenCanvas(w, h);
        context = canvas.getContext("webgpu");
        context.configure({ device, format: "bgra8unorm", alphaMode: "opaque" });
        load = pipeline("fromVideo", net.inputTexture(net.nextInput([])).format);
        store = pipeline("fromImage", "bgra8unorm");
        countStill = hudPipeline("count", "r8unorm");
        mixed = hudPipeline("mixed", "bgra8unorm");
        ages?.forEach(texture => texture.destroy());
        ages = [0, 1].map(() => device.createTexture({ size: [w, h], format: "r8unorm",
            usage: GPUTextureUsage.RENDER_ATTACHMENT | GPUTextureUsage.TEXTURE_BINDING }));
        moving ??= device.createBuffer({ size: 16, usage: GPUBufferUsage.UNIFORM | GPUBufferUsage.COPY_DST });
        width = w; height = h; previous = null;
    };
    // Real and generated frames take the same path, so their colors match exactly.
    const toFrame = (texture, timestamp) => {
        draw(store, context.getCurrentTexture(), texture.createView());
        return new VideoFrame(canvas, { timestamp, alpha: "discard" });
    };

    // The card cannot keep up: first a smaller network, then no upscaling, and only then the plain stream for a
    // while. The first measurements after a change still contain the work of setting it up.
    const measure = (start, limit) => {
        if (count % 15 === 0) device.queue.onSubmittedWorkDone().then(() => {
            costs.push(performance.now() - start);
            if (costs.length < 5) return;
            stats.ms = Math.round(costs.sort((a, b) => a - b)[2] * 10) / 10;
            costs = [];
            const late = stats.ms > limit;
            stats.slow = false;
            if (!late) strikes = 0;
            else if (++strikes > 1) {
                strikes = 0;
                if (!upscaler) {
                    stats.slow = true;
                    pausedUntil = performance.now() + 15000;
                    return;
                }
                sizes = sizes.slice(sizes.findIndex(([size]) => size === upscaler.size) + 1);
                rebuild = true;
            }
        });
    };

    try {
        while (state.alive) {
            const { value: frame, done } = await reader.read();
            if (done) break;
            const start = performance.now(), time = frame.timestamp * unit / 1000, step = time - lastTime;
            const hdr = ["pq", "hlg"].includes(frame.colorSpace?.transfer);
            lastTime = time;
            count++;
            if (step > 5 && step < 90) {
                gap += (step - gap) * .1;
                longest = Math.max(step, longest - step * .01);
                delay += Math.max(-.5, Math.min(4, Math.min(longest / 2 + jitter + Math.max(WORK[0], Math.min(stats.ms, WORK[1])), 60) - delay));
            }
            // A jump in time starts a new timeline.
            if (step <= 0 || step > 1000) { base = Infinity; recent = []; }
            // The quickest of the last arrivals. Follows a slower network within moments. The usual distance
            // from it is how unevenly frames arrive, and the delay covers that too.
            recent.push(start - time);
            if (recent.length > 15) recent.shift();
            const sorted = [...recent].sort((a, b) => a - b);
            base = Math.min(base + 4, sorted[0]);
            jitter = sorted[Math.floor(sorted.length * .8)] - sorted[0];

            if (start - since > 1000) {
                const seconds = (start - since) / 1000;
                Object.assign(stats, { in: Math.round(count / seconds), out: Math.round(made / seconds),
                    width: frame.displayWidth, height: frame.displayHeight });
                if (1000 / gap < fast) fastSince = 0;
                else fastSince ||= start;
                stats.fast = fastSince > 0 && start - fastSince > 8000;
                postMessage({ id, stats: { ...stats } });
                count = made = 0;
                since = start;
            }
            if (engine && first && !net && !hdr && 1000 / gap < fast) await open(frame.displayWidth, frame.displayHeight);
            if (hdr || start < pausedUntil) {
                previous = null;
                send(frame, 0);
                continue;
            }
            if (!engine || 1000 / gap >= fast) {
                previous = null;
                send(await finish(frame), 0);
                measure(start, gap);
                continue;
            }

            if (frame.displayWidth !== width || frame.displayHeight !== height) await open(frame.displayWidth, frame.displayHeight);
            const slot = net.nextInput(previous === null ? [] : [previous]), input = net.inputTexture(slot);
            draw(load, input, device.importExternalTexture({ source: frame }));
            frame.close();
            net.push(slot, time);
            if (previous !== null && step > 1000 / fast && step < 90) {
                const { kind, mean, lost } = await net.classify(previous, slot), before = net.inputTexture(previous);
                ages.reverse();
                drawHud(countStill, ages[0], { 0: before.createView(), 1: input.createView(), 2: ages[1].createView() });
                const at = showAt(time - step / 2);
                // No new frame where the motion is lost across a missing frame, or where its moment has passed.
                const hopeless = step > 45 && lost > .5;
                if (kind === "motion" && !hopeless && at > performance.now() - 4 && net.generate(.5, 0) !== false) {
                    const strength = Math.max(0, Math.min(1, (mean - .02) / .03));
                    device.queue.writeBuffer(moving, 0, new Float32Array([strength, 0, 0, 0]));
                    drawHud(mixed, context.getCurrentTexture(), { 0: before.createView(), 1: input.createView(),
                        2: ages[0].createView(), 3: net.outputTexture(0).createView(), 4: { buffer: moving } });
                    send(await finish(new VideoFrame(canvas, { timestamp: (time - step / 2) * 1000, alpha: "discard" })), at);
                }
            }
            send(await finish(toFrame(input, time * 1000)), showAt(time));
            previous = slot;

            measure(start, gap / 2);
        }
    } finally {
        state.alive = false;
        reader.cancel().catch(() => {});
        await queue;
        writer.close().catch(() => {});
        upscaler?.free();
        net?.free();
        ages?.forEach(texture => texture.destroy());
        streams.delete(id);
    }
}

onmessage = ({ data }) => {
    const failed = e => postMessage({ error: String(e?.message ?? e) });
    if (data.type === "init") { ready = init(data); ready.catch(failed); }
    if (data.type === "start") {
        const state = { alive: true, upscale: data.upscale };
        streams.set(data.id, state);
        run(data, state).catch(failed);
    }
    if (data.type === "upscale" && streams.has(data.id)) streams.get(data.id).upscale = data.on;
    if (data.type === "stop" && streams.has(data.id)) streams.get(data.id).alive = false;
};
