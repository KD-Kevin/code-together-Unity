import { existsSync, mkdirSync, readFileSync, renameSync, writeFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { pathToFileURL } from "node:url";
import { randomBytes, randomUUID, timingSafeEqual } from "node:crypto";
import { createServer } from "node:net";
import { ManagedSceneSync, sceneSync } from "./ManagedSceneSync.mjs";
import { ManagedSceneGuides, sceneGuide } from "./ManagedSceneGuides.mjs";

const maxPlayersKey = "code-together.session.max-users";
const contextPing = "code-together.context-ping";
const contextScene = "code-together.context-scene";
const sceneView = "code-together.scene-view";
const sceneId = /^[a-f0-9]{32}$/;
const scenes = new WeakMap();
const lastPing = new WeakMap();
const views = new WeakMap();
const lastView = new WeakMap();
const [source, directory, portText, name, maxUsersText = "16"] = process.argv.slice(2);
const password = process.env.CODE_TOGETHER_SERVER_PASSWORD ?? "";
delete process.env.CODE_TOGETHER_SERVER_PASSWORD;

const status = join(directory, "status");
const stopFile = join(directory, "stop");
let server;
let timer;
let closing = false;
let settingsPipe;
const options = { port: Number(portText), mode: "hosted", name, password };
let maxUsers = Number(maxUsersText);
const validMaxPlayers = value => Number.isInteger(value) && value >= 2 && value <= 2147483647;

function report(value) {
    const temporary = status + ".tmp";
    writeFileSync(temporary, value);
    renameSync(temporary, status);
}

async function stop() {
    if (closing) return;
    closing = true;
    clearInterval(timer);
    settingsPipe?.close();
    await server?.close().catch(() => {});
}

function writeHistory(entry) {
    writeFileSync(entry + ".tmp", JSON.stringify({ name: options.name, port: options.port, passwordRequired: options.password.length > 0, maxUsers }));
    renameSync(entry + ".tmp", entry);
}

function startSettings(entry) {
    const pipeId = randomUUID();
    const adminKey = randomBytes(32);
    settingsPipe = createServer(socket => {
        socket.setEncoding("utf8");
        socket.setTimeout(2000, () => socket.destroy());
        socket.on("error", () => {});
        let request = "";
        socket.on("data", chunk => {
            request += chunk;
            if (request.length > 8192) { socket.destroy(); return; }
            const end = request.indexOf("\n");
            if (end < 0) return;
            socket.removeAllListeners("data");
            try {
                const update = JSON.parse(request.slice(0, end));
                const suppliedKey = typeof update.key === "string" ? Buffer.from(update.key, "hex") : Buffer.alloc(0);
                if (suppliedKey.length !== adminKey.length || !timingSafeEqual(suppliedKey, adminKey)) {
                    socket.end("Not authorized.\n");
                    return;
                }
                if (Number.isInteger(update.sceneHostClient)) {
                    socket.end(server.sceneSync.claimHost(update.sceneHostClient) ? "ok\n" : "Unity client unavailable.\n");
                    return;
                }
                if (typeof update.name !== "string" || !update.name.trim() || update.name.length > 80 || /[\r\n\0]/.test(update.name) ||
                    !validMaxPlayers(update.maxUsers) ||
                    (update.password !== undefined && (typeof update.password !== "string" || update.password.length > 256))) {
                    socket.end("Invalid session settings.\n");
                    return;
                }
                options.name = update.name.trim();
                if (update.password !== undefined) options.password = update.password;
                if (maxUsers !== update.maxUsers) {
                    maxUsers = update.maxUsers;
                    server.publishMaxPlayers();
                }
                try { writeHistory(entry); } catch { /* Live settings remain active if the local history is unavailable. */ }
                socket.end("ok\n");
            } catch {
                socket.end("Invalid session settings.\n");
            }
        });
    });
    settingsPipe.on("error", () => {});
    settingsPipe.listen("\\\\.\\pipe\\CodeTogether-HostSettings-" + pipeId, () => {
        try { writeFileSync(join(directory, "settings-pipe"), JSON.stringify({ id: pipeId, key: adminKey.toString("hex") })); }
        catch { settingsPipe.close(); }
    });
}

try {
    if (!validMaxPlayers(maxUsers))
        throw Object.assign(new Error(), { code: "INVALID_USER_LIMIT" });
    const module = await import(pathToFileURL(join(source, "SharedServer.ts")).href);
    const { SharedServer } = module.default ?? module;
    const scopesFile = process.env.SHARED_PERSPECTIVE_SCOPES_FILE;
    const workspaceScopes = scopesFile ? JSON.parse(readFileSync(scopesFile, "utf8")) : undefined;
    if (existsSync(stopFile)) process.exit(0);
    options.workspaceScopes = workspaceScopes;
    if (typeof SharedServer.prototype.joinMemberKey === "function") {
        const storage = await import(pathToFileURL(join(source, "ModerationStore.ts")).href);
        const { openModerationStore } = storage.default ?? storage;
        const configFile = process.env.SHARED_PERSPECTIVE_CONFIG_FILE;
        const access = configFile ? JSON.parse(readFileSync(configFile, "utf8"))?.network?.access : undefined;
        const file = process.env.SHARED_PERSPECTIVE_MODERATION_FILE ??
            join(dirname(dirname(directory)), "moderation", "hosted-" + options.port + ".json");
        options.moderation = await openModerationStore(file, "hosted", access);
    }
    // Shared Perspective currently exposes no public admission hook for managed hosts.
    const supportsSettings = typeof SharedServer.prototype.handleJoin === "function" && typeof SharedServer.prototype.send === "function";
    class ManagedHost extends SharedServer {
        sceneSync = new ManagedSceneSync(this);
        sceneGuides = new ManagedSceneGuides(this);
        send(socket, message) {
            if (supportsSettings && message.type === "session.info") {
                message.data.maxUsers = maxUsers;
                message.data.userCount ??= new Set(Array.from(this.clients.values(), client => client.user)).size;
            }
            super.send(socket, message);
        }

        publishMaxPlayers() {
            const value = String(maxUsers);
            this.data.set(maxPlayersKey, value);
            this.broadcast({ type: "session.data.changed", route: "all", data: { key: maxPlayersKey, value } });
        }

        updateStringData(client, message) {
            if (message.type === "session.data.set" && message.data?.key === maxPlayersKey) {
                this.error(client.socket, "Only the host can change Max Users.", message.requestId);
                return;
            }
            if (message.type === "session.data.set" && message.data?.key === contextPing) {
                this.error(client.socket, "Context Ping support is set by the host.", message.requestId);
                return;
            }
            if (message.type === "session.data.set" && (message.data?.key === sceneSync || message.data?.key === sceneGuide)) return;
            if (message.type === "session.data.set" && message.data?.key === sceneView) {
                this.error(client.socket, "Scene Presence support is set by the host.", message.requestId);
                return;
            }
            super.updateStringData(client, message);
        }

        handleJSON(client, message) {
            if (message.type === sceneGuide) return this.sceneGuides.handle(client, message);
            if (message.type === sceneSync) return this.sceneSync.handle(client, message);
            if (message.type === sceneView) {
                if (message.route === "server" && client.presence.ownerApp === "unity" && client.user.participantKind === "human")
                    this.updateSceneView(client, message.data);
                return;
            }
            if (message.type !== contextScene && message.type !== contextPing) return super.handleJSON(client, message);
            const scene = message.data?.scene;
            if (client.presence.ownerApp !== "unity" || typeof scene !== "string") return;
            if (message.type === contextScene && message.route === "server") {
                if (sceneId.test(scene)) scenes.set(client, scene);
                else if (!scene) scenes.delete(client);
                return;
            }
            if (message.type !== contextPing || message.route !== "others" || scenes.get(client) !== scene) return;
            const { x, y, z } = message.data;
            if (!Number.isFinite(x) || !Number.isFinite(y) || !Number.isFinite(z) || Math.max(Math.abs(x), Math.abs(y), Math.abs(z)) > 1e7) return;
            const now = Date.now();
            if (now - (lastPing.get(client) ?? 0) < 350) return;
            lastPing.set(client, now);
            const ping = { type: contextPing, route: "target", sourceUserId: client.user.userId, data: { scene, x, y, z } };
            for (const target of this.clients.values()) {
                if (target !== client && scenes.get(target) === scene) this.send(target.socket, ping);
            }
        }

        updateSceneView(client, data) {
            const scene = data?.scene;
            if (typeof scene !== "string" || (scene !== "" && !sceneId.test(scene))) return;
            const { x, y, z, qx, qy, qz, qw } = data;
            if (scene) {
                if (![x, y, z].every(value => Number.isFinite(value) && Math.abs(value) <= 1e7) ||
                    ![qx, qy, qz, qw].every(Number.isFinite)) return;
                const length = Math.hypot(qx, qy, qz, qw);
                if (length < 0.99 || length > 1.01) return;
            }
            const now = Date.now();
            if (scene && now - (lastView.get(client) ?? 0) < 50) return;
            lastView.set(client, now);
            const previous = views.get(client);
            if (previous && scene !== previous.scene) this.removeSceneView(client);
            if (!scene) return;

            const pose = { scene, x, y, z, qx, qy, qz, qw };
            views.set(client, pose);
            for (const target of this.clients.values()) {
                const targetPose = views.get(target);
                if (target.user.userId === client.user.userId || targetPose?.scene !== scene) continue;
                this.sendSceneView(target, client, pose);
                if (previous?.scene !== scene) this.sendSceneView(client, target, targetPose);
            }
        }

        sendSceneView(target, source, data) {
            this.send(target.socket, { type: sceneView, route: "target", sourceClientId: source.id, sourceUserId: source.user.userId, data });
        }

        removeSceneView(client) {
            const previous = views.get(client);
            if (!previous) return;
            views.delete(client);
            for (const target of this.clients.values()) {
                if (target.user.userId !== client.user.userId && views.get(target)?.scene === previous.scene)
                    this.sendSceneView(target, client, { scene: previous.scene, removed: true });
            }
        }

        onDisconnect(socket, publishModeration) {
            const client = this.getClient(socket);
            if (client) {
                this.removeSceneView(client);
                this.sceneSync.remove(client);
                this.sceneGuides.remove(client);
            }
            super.onDisconnect(socket, publishModeration);
        }

        publishModeration() {
            super.publishModeration();
            this.sceneSync.refreshPermissions();
        }

        handleJoin(socket, message) {
            if (maxUsers && message.route === "server" && this.pending.has(socket)) {
                const active = new Set(Array.from(this.clients.values(), client => client.user));
                const key = typeof this.joinMemberKey === "function" ? this.joinMemberKey(socket, message.data) : message.data?.identityKey;
                const existing = this.userKeys.get(key);
                if (active.size >= maxUsers && !active.has(existing)) {
                    this.rejectJoin(socket, "The session has reached its maximum number of users.", message.requestId);
                    return;
                }
                // Shared Perspective clears session data when the last client leaves.
                this.data.set(maxPlayersKey, String(maxUsers));
                this.data.set(contextPing, "1");
                this.data.set(sceneView, "1");
                this.data.set(sceneSync, "1");
                this.data.set(sceneGuide, "1");
            }
            super.handleJoin(socket, message);
        }
    }
    server = new ManagedHost(options);
    const canManageSettings = supportsSettings && server.pending instanceof Set && server.clients instanceof Map &&
        server.userKeys instanceof Map && typeof server.data?.set === "function" &&
        ["rejectJoin", "broadcast", "updateStringData", "handleJSON", "error", "onDisconnect", "getClient"].every(method => typeof SharedServer.prototype[method] === "function");
    if (!canManageSettings) throw Object.assign(new Error(), { code: "USER_LIMIT_UNSUPPORTED" });
    await server.ready;
    const history = join(dirname(dirname(directory)), "hosted");
    mkdirSync(history, { recursive: true });
    const entry = join(history, server.sessionId + ".json");
    writeHistory(entry);
    startSettings(entry);
    writeFileSync(join(directory, "session-id"), server.sessionId);
    report(String(server.port));
    timer = setInterval(() => {
        if (existsSync(stopFile)) void stop();
    }, 250);
    process.once("SIGTERM", stop);
    process.once("SIGINT", stop);
} catch (error) {
    const messages = {
        EADDRINUSE: "This port is already in use.",
        EACCES: "The server could not access the port or its local files.",
        ERR_MODULE_NOT_FOUND: "Shared Perspective dependencies could not be loaded.",
        INVALID_USER_LIMIT: "Enter a whole number of at least 2 for Max Users.",
        USER_LIMIT_UNSUPPORTED: "This Shared Perspective version does not support Max Users."
    };
    report(messages[error.code] ?? "Shared Perspective could not start this server.");
    await stop();
    process.exitCode = 1;
}
