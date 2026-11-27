export const sceneGuide = "code-together.scene-guide";
const idPattern = /^[a-f0-9]{32}$/;
const maxPoints = 2048;
const maxBytes = maxPoints * 12;
const maxServerBytes = 24 * 1024 * 1024;

export class ManagedSceneGuides {
    constructor(host) {
        this.host = host;
        this.rooms = new Map();
        this.members = new Map();
        this.bytes = 0;
    }

    handle(client, message) {
        if (message.route !== "server" || client.presence.ownerApp !== "unity" || client.user.participantKind !== "human") return;
        const { scene, state, transfer: id, text } = message.data ?? {};
        if (state === "location") {
            if (scene !== "" && !idPattern.test(scene ?? "")) return;
            if (!scene) {
                this.members.delete(client);
                return;
            }
            const room = this.rooms.get(scene);
            this.members.set(client, { scene, page: room?.keys() ?? [][Symbol.iterator]() });
            this.send(client, { scene, state: "replay" });
            return;
        }

        const member = this.members.get(client);
        if (!member || member.scene !== scene) return;
        let room = this.rooms.get(scene);
        if (state === "next") {
            if (!member.page) return;
            // Resolve each entry at send time so intervening edits cannot resurrect deleted strokes.
            for (let count = 0; count < 4; count++) {
                const next = member.page.next();
                if (next.done) {
                    member.page = null;
                    this.send(client, { scene, state: "done" });
                    return;
                }
                const stroke = room?.get(next.value);
                if (stroke) this.sendStroke(client, scene, next.value, stroke);
            }
            this.send(client, { scene, state: "more" });
            return;
        }
        if (!idPattern.test(id ?? "")) return;
        const existing = room?.get(id);
        if (existing && existing.user !== client.user) return;
        if (state === "delete") {
            if (!existing) return;
            room.delete(id);
            this.bytes -= existing.stroke.length;
            for (const [peer, target] of this.members)
                if (peer !== client && target.scene === scene) this.send(peer, { scene, state, transfer: id });
            return;
        }
        if (state !== "put" || typeof text !== "string" || text.length > maxBytes * 4 / 3 || !/^[a-zA-Z0-9+/]+={0,2}$/.test(text)) return;
        const stroke = Buffer.from(text, "base64");
        if (stroke.length < 24 || stroke.length > maxBytes || stroke.length % 12 !== 0) return;
        for (let i = 0; i < stroke.length; i += 4) {
            const value = stroke.readFloatLE(i);
            if (!Number.isFinite(value) || Math.abs(value) > 1e7) return;
        }
        const total = this.bytes - (existing?.stroke.length ?? 0) + stroke.length;
        if ((!existing && (room?.size ?? 0) >= 512) || total > maxServerBytes) {
            this.send(client, { scene, state: "rejected", transfer: id, text: "The session guide limit was reached." });
            return;
        }
        if (!room) this.rooms.set(scene, room = new Map());
        const entry = { user: client.user, stroke };
        room.set(id, entry);
        this.bytes = total;
        for (const [peer, target] of this.members)
            if (peer !== client && target.scene === scene) this.sendStroke(peer, scene, id, entry);
    }

    sendStroke(target, scene, id, stroke) {
        this.send(target, { scene, state: "put", transfer: id, text: stroke.stroke.toString("base64"),
            userId: stroke.user.userId, value: stroke.user.color, owned: target.user === stroke.user });
    }

    send(target, data) {
        this.host.send(target.socket, { type: sceneGuide, route: "target", data });
    }

    remove(client) {
        this.members.delete(client);
    }
}

