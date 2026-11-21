import { existsSync, readFileSync, renameSync, writeFileSync } from "node:fs";
import { join } from "node:path";
import { pathToFileURL } from "node:url";

const [source, directory, portText, name] = process.argv.slice(2);
const password = process.env.CODE_TOGETHER_SERVER_PASSWORD ?? "";
delete process.env.CODE_TOGETHER_SERVER_PASSWORD;

const status = join(directory, "status");
const stopFile = join(directory, "stop");
let server;
let timer;
let closing = false;

function report(value) {
    const temporary = status + ".tmp";
    writeFileSync(temporary, value);
    renameSync(temporary, status);
}

async function stop() {
    if (closing) return;
    closing = true;
    clearInterval(timer);
    await server?.close().catch(() => {});
}

try {
    const module = await import(pathToFileURL(join(source, "SharedServer.ts")).href);
    const { SharedServer } = module.default ?? module;
    const scopesFile = process.env.SHARED_PERSPECTIVE_SCOPES_FILE;
    const workspaceScopes = scopesFile ? JSON.parse(readFileSync(scopesFile, "utf8")) : undefined;
    if (existsSync(stopFile)) process.exit(0);
    server = new SharedServer({ port: Number(portText), mode: "hosted", name, password, workspaceScopes });
    await server.ready;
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
        ERR_MODULE_NOT_FOUND: "Shared Perspective dependencies could not be loaded."
    };
    report(messages[error.code] ?? "Shared Perspective could not start this server.");
    await stop();
    process.exitCode = 1;
}
