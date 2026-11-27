import { existsSync, rmSync, rmdirSync, statSync, writeFileSync } from "node:fs";
import { join } from "node:path";
import { pathToFileURL } from "node:url";

const [source, directory, sessionId, editorPid] = process.argv.slice(2);
const ready = join(directory, "ready");
const release = join(directory, "release");
let client;
let timer;
let closing = false;

function close() {
    if (closing) return;
    closing = true;
    if (timer) clearInterval(timer);
    client?.close();
    rmSync(ready, { force: true });
    rmSync(release, { force: true });
    try { rmdirSync(directory); } catch {}
}

try {
    const loaded = await import(pathToFileURL(join(source, "LocalSessionIpc.ts")).href);
    const { LocalSessionConnection } = loaded.default ?? loaded;
    client = await LocalSessionConnection.open();
    if (client.state.phase !== "active" || client.state.server?.sessionId !== sessionId || existsSync(release)) {
        close();
    } else {
        client.once("closed", close);
        client.on("event", event => {
            if (event.type === "state" && (event.state.phase !== "active" || event.state.server?.sessionId !== sessionId)) close();
        });
        timer = setInterval(() => {
            if (existsSync(release)) return close();
            try {
                if (Date.now() - statSync(ready).mtimeMs >= 180_000) return close();
                process.kill(Number(editorPid), 0);
            } catch { close(); }
        }, 250);
        writeFileSync(ready, "");
    }
} catch {
    close();
    process.exitCode = 1;
}
