import { randomUUID } from "node:crypto";

export const sceneSync = "code-together.scene-sync";
const guid = /^[a-f0-9]{32}$/;
const chunkSize = 24576;
const chunkBatch = 8;
const maxBytes = 16 * 1024 * 1024;
const maxParts = Math.ceil(maxBytes / chunkSize);
const modes = new Set(["active", "discrete", "join", "off"]);

export class ManagedSceneSync {
    constructor(host) {
        this.host = host;
        this.members = new Map();
        this.latest = new Map();
        this.uploads = new Map();
        this.authorities = new Map();
        this.admins = new Set();
        this.hostClient = null;
        this.startUntil = Date.now() + 2500;
    }

    claimHost(clientId) {
        const client = [...this.host.clients.values()].find(item => item.id === clientId && item.presence.ownerApp === "unity");
        if (!client) return false;
        this.hostClient = client;
        this.permission(client);
        const member = this.members.get(client);
        if (member?.scene) this.elect(member.scene);
        return true;
    }

    permission(client) {
        const role = this.role(client);
        this.send(client, client, { state: "permission", mode: role === "owner" ? "host" : role === "admin" ? "admin" : "" });
    }

    role(client) {
        return this.host.memberRole?.(client) ?? (client === this.hostClient ? "owner" : this.admins.has(client) ? "admin" : "member");
    }

    refreshPermissions() {
        for (const client of this.members.keys()) this.permission(client);
    }

    elect(scene) {
        if (!scene) return;
        const current = this.authorities.get(scene);
        const candidates = [...this.members].filter(([, member]) => member.scene === scene).map(([client]) => client);
        if (!candidates.length) {
            this.authorities.delete(scene);
            return;
        }
        if (current && candidates.includes(current.client)) {
            if (current.locked || Date.now() > current.startUntil) return;
            const preferred = candidates.find(client => this.role(client) === "owner") ?? candidates.find(client => this.role(client) === "admin");
            if (!preferred || current.client === preferred || this.latest.has(scene) || this.uploads.has(current.client)) return;
            current.client = preferred;
        } else {
            this.authorities.set(scene, { client: current ? candidates[0] :
                candidates.find(client => this.role(client) === "owner") ?? candidates.find(client => this.role(client) === "admin") ?? candidates[0],
                locked: Boolean(current), startUntil: this.startUntil });
        }
        this.publishAuthority(scene);
    }

    publishAuthority(scene, only) {
        const authority = this.authorities.get(scene)?.client;
        if (!authority) return;
        for (const [client, member] of this.members)
            if (member.scene === scene && (!only || only === client))
                this.send(client, authority, { state: "authority", scene, userId: authority.user.userId, clientId: authority.id });
    }

    handle(client, message) {
        if (message.route !== "server" || client.presence.ownerApp !== "unity" || client.user.participantKind !== "human") return;
        const data = message.data;
        if (data?.state === "assign" || data?.state === "admin") {
            const role = this.role(client);
            if (role !== "owner" && (data.state !== "assign" || role !== "admin")) return;
            const target = [...this.members.keys()].find(peer => peer.id === data.clientId);
            if (!target) return;
            if (data.state === "admin" && this.host.memberRole?.(client) === undefined && target !== this.hostClient) {
                if (data.mode === "grant") this.admins.add(target);
                else this.admins.delete(target);
                this.permission(target);
                for (const peer of this.members.keys()) this.send(peer, target, { state: "admin-status", mode: this.admins.has(target) ? "admin" : "" });
            } else if (data.state === "assign") {
                const scene = this.members.get(target)?.scene;
                if (!scene) return;
                this.authorities.set(scene, { client: target, locked: true });
                this.publishAuthority(scene);
            }
            return;
        }
        if (data?.state === "location") {
            if (typeof data.scene !== "string" || (data.scene !== "" && !guid.test(data.scene)) || !modes.has(data.mode) ||
                typeof data.text !== "string" || data.text.length > 240) return;
            const previous = this.members.get(client);
            const member = previous?.scene === data.scene ? previous : { scene: data.scene, revision: null };
            Object.assign(member, { label: data.text, mode: data.mode });
            this.members.set(client, member);
            if (previous?.scene !== data.scene) {
                this.uploads.delete(client);
                this.release(previous?.scene);
                this.elect(previous?.scene);
            }
            this.elect(data.scene);
            this.publishAuthority(data.scene, client);
            this.permission(client);
            if (!previous) {
                for (const [peer, member] of this.members) {
                    if (peer === client) continue;
                    this.send(client, peer, { state: "location", scene: member.scene, text: member.label });
                    if (this.admins.has(peer)) this.send(client, peer, { state: "admin-status", mode: "admin" });
                }
            }
            for (const peer of this.members.keys())
                if (peer !== client) this.send(peer, client, { state: "location", scene: data.scene, text: data.text });
            return;
        }

        const member = this.members.get(client);
        if (!member?.scene || member.scene !== data?.scene) return;
        if (data.state === "done") {
            if (member.receiving === data.revision) {
                if (data.mode === "ok" && !member.delivery?.proposal) member.revision = member.receiving;
                member.receiving = null;
                member.delivery = null;
            }
            return;
        }
        const now = Date.now();
        if (member.receiving && now >= member.receivingUntil) {
            member.receiving = null;
            member.delivery = null;
        }
        if (data.state === "next") {
            const delivery = member.delivery;
            if (!member.receiving || member.receiving !== data.revision || !delivery || data.part !== delivery.part) return;
            const end = Math.min(delivery.part + chunkBatch, delivery.parts);
            while (delivery.part < end) {
                const part = delivery.part++;
                const text = delivery.bytes.subarray(part * chunkSize, (part + 1) * chunkSize).toString("base64");
                this.send(client, delivery.source, { state: "chunk", scene: member.scene, transfer: member.receiving, part, text });
            }
            member.receivingUntil = now + 30000;
            return;
        }
        if (this.uploads.has(client) && now - this.uploads.get(client).updated > 10000) this.uploads.delete(client);
        if (data.state === "pull") {
            if (member.receiving || this.uploads.has(client)) return;
            const latest = this.latest.get(member.scene);
            if (latest && latest.source.user.userId !== client.user.userId) this.deliver(client, member, latest, null);
            else {
                // An already-present editor can seed a scene that has never been synchronized.
                const authority = this.authorities.get(member.scene)?.client;
                const authorityMode = this.members.get(authority)?.mode;
                const peer = authority && authority !== client && (authorityMode === "active" || authorityMode === "discrete");
                if (peer && !latest) this.send(authority, client, { state: "seed", scene: member.scene });
                this.send(client, client, { state: peer && !latest ? "waiting" : "empty", scene: member.scene });
                member.awaiting = Boolean(peer && !latest);
            }
            return;
        }
        if (data.state === "begin") {
            const proposal = data.mode === "proposal";
            const authority = this.authorities.get(member.scene)?.client;
            if (!proposal && authority !== client) {
                this.send(client, client, { state: "rejected", scene: member.scene, transfer: data.transfer, text: "Only the scene authority can publish a scene override." });
                return;
            }
            if (proposal && (!authority || authority === client || typeof data.text !== "string" || !data.text || data.text.length > 10000 ||
                data.base || this.uploads.has(authority) || this.members.get(authority)?.receiving)) {
                this.send(client, client, { state: "rejected", scene: member.scene, transfer: data.transfer, text: "The scene authority is busy or unavailable." });
                return;
            }
            if (!guid.test(data.transfer ?? "") || !Number.isInteger(data.parts) || data.parts < 0 || data.parts > maxParts ||
                !Number.isInteger(data.size) || data.size < 0 || data.size > maxBytes || data.parts !== Math.ceil(data.size / chunkSize) ||
                !Number.isInteger(data.prefix) || data.prefix < 0 || !Number.isInteger(data.suffix) || data.suffix < 0) return;
            const latest = this.latest.get(member.scene);
            if (member.receiving || this.uploads.has(client) || (data.base && (!latest || latest.revision !== data.base || data.prefix + data.suffix > latest.bytes.length)) ||
                (!data.base && (data.prefix || data.suffix)) || data.prefix + data.suffix + data.size > maxBytes) {
                this.send(client, client, { state: "retry", scene: member.scene, transfer: data.transfer });
                return;
            }
            if (member.lastUpload && now - member.lastUpload < 500) {
                this.send(client, client, { state: "retry", scene: member.scene, transfer: data.transfer });
                return;
            }
            member.lastUpload = now;
            const upload = { id: data.transfer, size: data.size, part: 0, chunks: [], prefix: data.prefix, suffix: data.suffix, base: data.base || null, updated: now, proposal: proposal ? data.text : null };
            this.uploads.set(client, upload);
            if (!upload.size) this.complete(client, member, upload);
            return;
        }
        const upload = this.uploads.get(client);
        if (data.state !== "chunk" || !upload || data.transfer !== upload.id || data.part !== upload.part ||
            typeof data.text !== "string" || data.text.length > 32768 || !/^[a-zA-Z0-9+/]+={0,2}$/.test(data.text)) return;
        const bytes = Buffer.from(data.text, "base64");
        if (bytes.length !== Math.min(chunkSize, upload.size - upload.part * chunkSize)) return;
        upload.updated = now;
        upload.chunks.push(bytes);
        upload.part++;
        if (upload.part * chunkSize >= upload.size) this.complete(client, member, upload);
    }

    complete(source, member, upload) {
        this.uploads.delete(source);
        const authority = this.authorities.get(member.scene)?.client;
        const authorityMember = this.members.get(authority);
        if (upload.proposal) {
            if (!authorityMember || authority === source || authorityMember.receiving || this.uploads.has(authority)) {
                this.send(source, source, { state: "rejected", scene: member.scene, transfer: upload.id, text: "The scene authority is busy or unavailable." });
                return;
            }
            this.deliver(authority, authorityMember, { scene: member.scene, source, revision: upload.id,
                bytes: Buffer.concat(upload.chunks, upload.size), proposal: upload.proposal }, null);
            this.send(source, source, { state: "sent", scene: member.scene, transfer: upload.id });
            return;
        }
        if (authority !== source) {
            this.send(source, source, { state: "rejected", scene: member.scene, transfer: upload.id, text: "Scene authority changed during sync." });
            return;
        }
        const previous = this.latest.get(member.scene);
        if (upload.base && previous?.revision !== upload.base) {
            this.send(source, source, { state: "retry", scene: member.scene, transfer: upload.id });
            return;
        }
        const insert = Buffer.concat(upload.chunks, upload.size);
        const bytes = upload.base
            ? Buffer.concat([previous.bytes.subarray(0, upload.prefix), insert, previous.bytes.subarray(previous.bytes.length - upload.suffix)])
            : insert;
        if (!bytes.length) return;
        if (previous && bytes.equals(previous.bytes)) {
            member.revision = previous.revision;
            this.send(source, source, { state: "sent", scene: member.scene, transfer: upload.id, revision: previous.revision });
            return;
        }
        const latest = { scene: member.scene, source, revision: randomUUID().replaceAll("-", ""), bytes, notify: member.mode === "discrete" };
        this.latest.delete(member.scene);
        this.latest.set(member.scene, latest);
        if (this.latest.size > 8) this.latest.delete(this.latest.keys().next().value);
        member.revision = latest.revision;
        this.send(source, source, { state: "sent", scene: latest.scene, transfer: upload.id, revision: latest.revision });
        for (const [target, current] of this.members) {
            if (target.user.userId === source.user.userId || current.scene !== latest.scene ||
                this.uploads.has(target) || (current.receiving && Date.now() < current.receivingUntil) ||
                (!current.awaiting && current.mode !== "active" && current.mode !== "discrete")) continue;
            this.deliver(target, current, latest, upload.base === current.revision ? { ...upload, insert } : null);
        }
    }

    deliver(target, member, latest, patch) {
        const bytes = patch?.insert ?? latest.bytes;
        const parts = Math.ceil(bytes.length / chunkSize);
        member.awaiting = false;
        member.receiving = latest.revision;
        member.receivingUntil = Date.now() + 30000;
        member.delivery = { bytes, parts, part: 0, source: latest.source, proposal: latest.proposal };
        this.send(target, latest.source, { state: "receive", scene: latest.scene, transfer: latest.revision, revision: latest.revision,
            base: patch?.base, prefix: patch?.prefix ?? 0, suffix: patch?.suffix ?? 0, size: bytes.length, parts,
            mode: latest.proposal ? "proposal" : latest.notify ? "discrete" : undefined, text: latest.proposal });
    }

    send(target, source, data) {
        this.host.send(target.socket, { type: sceneSync, route: "target", sourceClientId: source.id, sourceUserId: source.user.userId, data });
    }

    release(scene) {
        if (scene && ![...this.members.values()].some(member => member.scene === scene)) this.latest.delete(scene);
    }

    remove(client) {
        const member = this.members.get(client);
        this.members.delete(client);
        this.uploads.delete(client);
        this.admins.delete(client);
        if (this.hostClient === client) this.hostClient = null;
        this.release(member?.scene);
        this.elect(member?.scene);
        if (member) for (const target of this.members.keys()) this.send(target, client, { state: "location", scene: "", text: "" });
    }
}

