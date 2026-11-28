# Code Together for Unity · Technical Design

Design reference for the Unity 6.3 editor adapter. This document records the user-facing state model, the ownership of shared data, and the reasoning behind the current behavior. [README](README.md) covers installation. The Unity implementation and its underlying dependencies are the reference when reproducing a behavior in another adapter.

## Contents

- [Design and ownership](#design-and-ownership)
- [Top bar and presence](#top-bar-and-presence)
- [User tab](#user-tab)
- [Connection tab](#connection-tab)
- [Session tab](#session-tab)
- [Chat tab](#chat-tab)
- [AI tab](#ai-tab)
- [Misc tab](#misc-tab)
- [Scene view interaction](#scene-view-interaction)
- [Shared settings and state sync](#shared-settings-and-state-sync)
- [Intended workflows](#intended-workflows)
- [Implementation map](#implementation-map)

## Design and ownership

Code Together is an editor collaboration layer. A developer can join a session from Unity, attach another supported application to the same session, and retain one identity across those clients. Unity owns scene affordances and local application of scene changes. Shared Perspective owns admission, the roster, routing, and session-wide roles. The local AI connector owns workspace attachments and agent requests. These three lifecycles can proceed independently.

| Decision | Reason and consequence |
| --- | --- |
| One developer with multiple app connections | Opening Unity and an IDE should appear as one person, with one session color and an app list. User capacity and connection status describe people where the host publishes a user count. |
| One current session per local coordinator | An app can join a session another app already joined, with an explicit action in Unity. Host discovery, Unity attachment, and process ownership each have their own status. |
| Server routing and per-scene filtering | Session chat reaches across adapters. Guide, ping, pose, and scene sync features need Unity scene identity to decide whether a payload belongs in the open scene. Hosts must advertise the relevant feature for supported collaboration paths. |
| Scene authority per scene | One peer publishes the current shared scene revision. Peers can propose their own objects and review incoming overrides. The project retains normal Unity scene files and asset dependencies. |
| Separate local AI workspace | The editor can ask an agent while multiplayer is offline. Explicit workspace attachment determines which applications can share an agent conversation. |
| Full-width collapsible cards | Each section can be scanned in a docked window. Rows with one action stay inline. Rows with several actions can use a second line when needed. |

The main window is available from **Tools → Blue Team Games → Code Together → Adapter**. The tab order is **User**, **Connection**, **Session**, **Chat**, **AI**, **Misc**. The active tab uses filled selection styling. The presence strip remains above the tabs. A configurable lower composer can expose chat and AI without moving away from the current settings page.

The figures are annotated Unity Editor captures. Screenshot Preview provides the example participants, saved sessions, and moderation entries.

## Top bar and presence

The top bar presents the local session state and the roster at a glance. The strip contains a session status label and, while Unity is joined, participant entries. Expanded mode shows animated avatars. **Minimize** switches to compact dots, and **Expand** restores the avatars. Hovering over a participant shows their name, activity, and connected apps. This preference follows the local profile.

![Annotated Unity top bar showing offline status and tab selection](docs/images/design/top-bar.png)

![Four preview participants with expanded presence and the joined session roster](docs/images/design/joined-roster.png)

| State | What the user sees |
| --- | --- |
| Offline | **No session connected**. The strip reserves its status location and hides the empty roster. |
| Session available from another local app | **Session available · Join in Unity**. The Connection or Session tab supplies the join action. |
| Joining | **Joining session.** The joined roster appears after admission. |
| Joined | The session name, the roster, and the compact/expanded control. The participant presentation uses the effective session color. |
| Reconnecting or script reload | Reconnect status takes the place of the active status while Unity reattaches. The reload helper is designed to preserve session continuity. |
| Leaving | **Leaving session.** The strip returns to the available or offline presentation once the transition completes. |

Presence is derived from activity across the developer’s applications. The UI distinguishes **In Engine**, **In IDE**, **Game-Style**, **Idle**, **Away**, and **Chatting** activity. Typing into a chat or AI composer can publish Chatting while connected. When work moves between apps, the intended visible transition is directly between their active states, with a short delay to absorb transient input. Scene camera indicators are a separate presentation of Unity pose data. Compact mode skips animated avatar updates, and expanded mode skips frame drawing for entries outside the horizontal viewport.

## User tab

**Profile** contains the display name and favorite-color palette. The display name is trimmed and must be 1–64 characters. Invalid input has inline feedback. A successful change updates the local profile and is published to the live roster when Unity is joined. The favorite color is a durable preference used by supported adapters on this computer.

![User tab in a joined session, with compact presence and separate favorite and session colors](docs/images/design/compact-roster.png)

![Session participant row and the Session Color picker opened from it](docs/images/design/session-color-picker.png)

| State | Color and editing behavior |
| --- | --- |
| Offline | The favorite palette is available. Local guide and ping presentation can use the favorite color. |
| Joined | The effective session color is shown separately. The server resolves color conflicts in the session. An accepted favorite change can also request that color for the current session. |
| Desired color in use | The session color picker disables colors already held by others. The favorite preference can still be saved independently. |
| Save or publication failure | The UI surfaces feedback. An existing session color remains authoritative until the roster reports a new one. |

Select your own row in **Session → Participants** to open the Session Color picker. **Favorite Color** is your saved preference across apps. **Session Color** is the color assigned to you in this session and used by your teammates’ UI. You can change it in either picker, subject to which colors are in use. Keeping the two colors separate lets teammates share a favorite while staying visually distinct in the scene.

## Connection tab

The Connection tab answers two questions. **Local Session** shows whether Unity is attached to the current local session. The surrounding cards handle what endpoint to use and what processes are available.

![Offline Connection tab with join-by-address and host controls](docs/images/design/offline.png)

![Visiting developer’s Favorites and Recent Connections with example servers](docs/images/design/saved-connections-guest.png)

**Level Workshop** is a favorite with four users online, **Art Review** is an offline favorite, and **Lighting Lab** is an online recent connection that requires a password. **Join** fills in the address and port. The developer then submits the join form with the password if required. A developer who previously hosted the session locally can see **Rehost** on their saved row.

![Connection tab while Unity reconnects to a known session](docs/images/design/reconnecting.png)

| Card | Controls and UI states |
| --- | --- |
| **Shared Perspective** | Runtime location and coordinator startup. Setup feedback identifies a missing runtime, an unavailable coordinator, or a startup problem. The runtime folder is shared through the local profile where supported. |
| **Local Session** | Offline instructions, **Join in Unity** when another local app owns the current connection, connected state with **Leave Session**, or an in-progress status during join, reconnect, and leave. |
| **Join by Address** | Hostname/IP, port, and optional password. The endpoint form reports invalid input or a failed join. An active local session or request in flight gates a competing join. |
| **Host a Session** | Starts a managed local host. Expanded **Settings** contain session name, port, password, and capacity controls. Host startup, coordinator attachment, and joining are separate steps that can report different errors. |
| **Local Servers** | Shows locally managed hosts and exposes the applicable stop action. A process can be running independently of this Unity client’s attachment. |
| **Favorites** | Explicitly saved endpoints with appropriate join, rehost, or unfavorite actions. An empty list has a dedicated message. |
| **Recent Connections** | Successful visits appear here. Select **Join** to populate the address form. **Rehost** uses saved host settings when Unity recognizes a locally owned session. **Favorite** and **Forget** update the corresponding local lists. |

Saved connections are probed independently of the current session. A row can show checking, online, offline, or status unavailable. Online may include a unique-user count and a password indicator. A host that omits the user count can still show **Online**. A saved entry is a remembered endpoint, so a teammate still needs its address for the first connection. The server browser uses local/visited/favorite information.

**Design decision.** Joining establishes a client connection while hosting establishes a server process. An application can leave or reload independently of another application. Stop the server when the intended action is to end that hosted session for everyone.

Standalone Shared Perspective servers have their own launch configuration and do not require a Unity-managed process. A standalone endpoint can offer common session features without advertising Unity’s managed scene features. Join by address still applies, and a saved endpoint remains useful even when local hosting is unavailable.

## Session tab

The Session tab brings together participant state, host settings, Unity scene synchronization, and moderation. Its section order is **Participants → Session Settings → Scene → Permissions → Allow List → Deny List → Active Bans**, with sections gated by session state or role.

![Unity Session tab before joining, showing the available session, Join in Unity, and editable local-host settings](docs/images/design/available-session.png)

![Visiting developer’s Unity Session tab before attaching, with Join in Unity and Leave Session](docs/images/design/guest-available-session.png)

When another app on the same computer is already connected, Unity offers **Join in Unity**. The host also sees **End Hosted Session** and can edit settings. A visiting developer sees **Leave Session** and can read the settings the host publishes.

### Participants and session settings

The roster shows one row per logical participant and summarizes the participant’s apps, current activity, and effective color. The local row opens the Session Color picker. The footer places connection status above the join and leave buttons so the actions fit in a narrow dock. Host settings include **Session Name**, **Max Users**, password state, **New Password**, **Remove Password**, and **Save Session Settings**. A supported local managed host can edit these controls. Other participants see the published values the server makes available.

### Scene settings and scene activity

**Sync Settings** contains the mode and its applicable controls. **Scene Activity** shows which scene each developer has open and identifies the scene authority. A supported authority action appears for eligible users. An inactive session hides the Scene section. An active session without a supported host, joined Unity editor, or saved scene shows why syncing is unavailable.

![Unity scene sync controls and activity list in the unsupported-host state](docs/images/design/scene-sync.png)

*The sync actions are disabled in this capture because the host lacks scene-sync support.*

| Mode | Expected sync behavior |
| --- | --- |
| **Discrete** · default | Changes can prompt discrete updates. The scene generally stays quiet between update events. |
| **Active** | Periodic checks use **Sync Rate**, with a default of five seconds and a supported range of 1–60 seconds. |
| **Join** | Request an initial sync when joining or entering the scene. Later updates can be requested with **Sync Scene**. |
| **Off** | Automatic scene transfer is disabled. **Sync Scene** remains the explicit request when its prerequisites are met. |

**Sync Scene** requests the shared revision. **Push Changes** lets a developer who is not the scene authority propose objects they created locally. **Review Scene Overrides** presents **Apply Update** and **Dismiss** for guarded incoming changes. While a transfer is active, competing sync controls are disabled and progress is displayed near the top middle of the Scene view. A repeated click does not queue a second sync.

Snapshots establish an initial baseline. The transfer can send a smaller delta when the relevant prior revision is available. Chunks carry larger payloads. The receiver applies only to the matching saved scene and skips objects whose required scripts, prefabs, or assets it cannot resolve. Local object ownership is tracked across script recompile. Live presence visuals are transient and excluded from synchronized scene content.

On a supported Unity-managed host, the first eligible participant in the scene normally takes authority. During initial contention the owner or admin can receive priority. An authorized user can use **Make Authority** to select another eligible Unity connection. If the authority leaves the scene or disconnects, another eligible connection can take over. Returning to the scene does not automatically reclaim an established authority.

### Permissions and access lists

**Permissions** shows the relevant moderation controls for each member, such as **Make Admin**, **Demote**, **Make Owner** for eligible standalone sessions, and **Ban**. A hosted session derives its owner from the host profile. A standalone session can use configured admins to assign an owner or bootstrap the first eligible human when no owner/admin is configured. Permission mutations go through Shared Perspective and use verified member identity.

![Session permissions showing an owner and the actions available for another member](docs/images/design/session-permissions.png)

The owner’s actions sit beside each member’s name and role. A regular member sees their role and the published session settings. The owner and admins see the access lists.

![Visiting developer’s Session tab showing the Member permission state](docs/images/design/guest-session.png)

![Unity Allow List, Deny List, and Active Bans in three independent sections](docs/images/design/access-lists.png)

The screenshot uses fictional people. It shows two permanent deny entries and two active bans with expiry dates. The owner can remove an entry to lift its restriction.

| Section | Expected behavior |
| --- | --- |
| **Allow List** | Admitted unknown members are added automatically. Removing an entry permits automatic re-addition on the next eligible join under the current open-admission policy. Unity hides **Remove** on your own row. Server-side self-removal protection requires the corresponding Shared Perspective update. |
| **Deny List** | Permanent bans appear here. Removing the entry lifts the permanent restriction. |
| **Active Bans** | Shows expiring bans with a local-time expiry. The menu offers one hour, one day, one week, one month (30 days), or permanent. Permanent uses the Deny List. |

The lists are independently collapsible and owner/admin gated. A ban kicks all clients belonging to the member and blocks later admission while in effect. This policy applies across adapters. Scene authority and scene-sync support are separate from the member’s session moderation role.

**Access state.** An ordinary member sees their role in Permissions. An owner or admin can see the applicable actions and lists. Empty lists have a distinct empty state. When the host does not support moderation, Unity reports that requirement and hides the privileged lists.

## Chat tab

The composer uses **Enter** to send and **Shift+Enter** for a new line. **Send** reflects text validity, connection state, and whether the transport is busy. History distinguishes participants, local AI replies, and server feedback. **Chat Input Lines** controls the editor height. The same controls can appear at the bottom of other tabs or in the Scene view.

| State | Interaction |
| --- | --- |
| Offline or available elsewhere | Ordinary multiplayer sending requires Unity to join. Local command paths can still act when their own prerequisites are met. |
| Joined, empty history | An empty-state message appears, with the composer available for new messages. |
| Joined, receiving and composing | The composer shares the session transcript with other supported displays. Enter sends, Shift+Enter adds a line. |
| Command or local AI reply | Replies are attributed to the relevant command sender or AI nickname. The local AI reply can also surface as a short Scene view notification. |

**Show Chat in Scene View** and **Show Chat at Bottom of Tabs** control placement. When both chat and AI request are available in a shared composer area, the UI uses **Chat** and **Request** selectors to avoid stacking both editors. The Chat tab places Chat first and the AI tab gives precedence to Request. These surfaces are views of the same workflows, so a developer can respond without abandoning the current editor task.

Examples of supported commands include `/users`, `/ping` for a server round-trip check, `/AI "Explain the marked area"`, and `/"Cody" "Review the last ping"`. The Scene view context ping is a different action from the chat latency command.

## AI tab

The tab separates request composition from workspace and agent management. The request surface appears at the top when a ready agent is available. Setup controls remain usable when the connector or agent is unavailable. Multiplayer membership is independent of AI workspace readiness.

![AI tab before a workspace or agent has been configured](docs/images/design/ai-setup.png)

![AI tab showing a ready request composer, an attached workspace, and a primary agent](docs/images/design/ai-ready.png)

### Workspace and agent states

| State | Available action and feedback |
| --- | --- |
| Workspace disconnected | **AI Setup** offers guided Codex setup. **Copy Setup Request for Work** prepares a request that can be pasted into a Work conversation. **Manual Setup** exposes **Start Local Workspace** and **Join Existing Workspace**. |
| Connecting or verifying | The tab reports progress. Concurrent workspace/agent control actions are limited until the current operation finishes. |
| Workspace attached | Shows the attached-app status and allows syncing the agent configuration, provider setup, or disconnecting. An existing workspace can associate multiple authorized adapters with the same agent conversation. |
| Agent missing setup | The row can identify a missing key, model ID, CLI, or provider connection. Save the corrected configuration and start the agent. |
| Agent off | Kept in the list with its settings. **Start** makes it eligible for requests after setup succeeds. |
| Agent on request and ready | Enter a prompt in **AI Request**, use `/AI` for the primary agent, or address a different ready agent by nickname. **Make Primary** changes the default. **Stop** switches the agent off. |
| Multiple agents | Each agent has its own provider, model, nickname, readiness, mode, budget, and applicable settings. Selecting or making one primary determines the default target. Direct addressing can select another ready agent. |

**AI Agents** provides **Add Agent**, **Model Library**, and per-agent **Settings**. Coding options are **Codex** and **Claude Code**. Chat options include **ChatGPT**, **Claude**, **Gemini**, **Grok**, **Ollama**, **Compatible API**, and **Custom**. Native Codex uses CLI sign-in. API providers require the relevant credential. Local Ollama requires a running service and a model. Consult the collapsible **Manual Setup Guide** for the provider-specific steps. Model Library supports manual identifiers and offers an OpenAI model lookup. Coding CLIs can use the provider default where available.

![Unity AI agent row and expanded settings with the model, mode, and edit permission highlighted](docs/images/design/agent-settings.png)

A saved primary Codex agent in **Off** mode. The expanded settings show its model, mode, daily request limit, and project-edit permission.

The request budget is configured per agent. The editor accepts a daily request limit and, for supported providers, an output-token limit. Zero means unlimited. The displayed budget period resets at midnight UTC. The supported interaction modes are **Off** and **On Request**. Selective and Active proactive behavior are future design options.

### Context and write authority

Unity exports a structured snapshot under `Library/CodeTogether/scene-context.json` when the active scene or relevant state changes. The request path collects the current scene context when it sends a prompt. The connector uses its adapter/workspace scope to associate context with the correct conversation. The project’s source files may be available to a coding agent through its CLI permissions.

| Context | Contents and scope |
| --- | --- |
| Active scene | Stable saved-scene identity and Unity project-relative scene path. An unsaved scene has no stable exchange identity. |
| Guides | Completed paths in the active scene, with IDs, owners, and world-space points. Closed regions can be reasoned about from the geometry, including circles or mixed strokes. A preview stroke is not a completed guide. |
| Last ping | Latest matching scene ping, sender ID, and world position. This reference can outlive the animated marker. Moving to another scene changes which ping is relevant. |
| Preferred Objects | Explicitly selected scene objects, project assets, or folders. These references give the request a starting point. Folder selection does not by itself grant broader provider access. |
| Coding agent capabilities | Codex has an explicit **Allow Codex to edit this project** option. Chat providers take prompt/context and return text. File writes depend on the provider and the approved project scope. |
| Scene controls | With a compatible running editor, the shared CLI can reping the last position or request a named agent’s model change through a local control exchange. |

Visual context is represented by exported data and explicit references. The tab does not continuously stream a screenshot or the full scene to the model. The connector is local, while an attached remote API or CLI service can process the prompt and context sent to it. Replies shown in Unity’s AI surfaces are local to the requesting app unless a user shares them.

The base CLI exposes `scene context`, `scene guides`, `scene areas`, `scene last-ping`, and `scene reping`. The area command can recognize a closed freehand path or stitch compatible paths with endpoints within tolerance. That makes “inside the lines I drew” usable even when the developer used several strokes. The CLI’s `--context FILE` option can target another exported snapshot when inspecting scene data. Reping requires the running editor and matching scene.

**Show AI Request in Scene View**, **Show AI Request at Bottom of Tabs**, and the input-size control are in the AI tab. A missing or stopped agent hides the request surface in the Scene view.

![Unity Scene view with Request selected, the no-ping state, and an empty prompt](docs/images/design/scene-request.png)

## Misc tab

| Card | Controls and purpose |
| --- | --- |
| **Drawing** | **Plane** supports Camera, Ground (XZ), and Scene (XY). The card exposes **Fixed Height**, **Follow Surfaces**, **Height Layer Mask**, **Snap**, **Line Width**, and pencil settings. Fixed Height applies to the fixed planes and **Sample Height** is specific to Ground (XZ). |
| **Context Ping** | Input options include middle, left, or right click, mouse back or forward, and Space. The modifier can be None, Shift, Control, or Alt. Surface Layers, Duration, Size, and Reduced Motion control presentation and placement. Default is Middle Click, five seconds, and scale 1. |
| **Scene Presence** | **Use Live Scene Presence** and applicable interpolation settings. A local preference can hide moving teammate markers without leaving the session. |
| **Audio** | Select and preview Join, Disconnect, and Ping clips independently. Volume belongs to the event, so changing the Ping volume leaves the other two levels alone. |

### Sound discovery and playback

![Unity Audio card with per-event selection, volume, and Preview Ping highlighted](docs/images/design/audio.png)

The Unity adapter scans these folders in the installed package:

```text
Packages/com.blueteamgames.code-together/Editor/Sounds/
├── Join/
├── Disconnect/
└── Ping/
```

In this repository that package lives inside `Code Together Unity Adapter/Packages/`. Put the original imported clip directly in the appropriate subfolder. The picker recognizes `.ogg`, `.wav`, `.mp3`, and `.aiff`. Once Unity imports the file, reopen or refresh the panel if the existing picker was built before the import, then choose it in **Misc → Audio** and use the event’s **Preview** button. An optional packaged `.wav.bytes` companion can provide PCM fallback playback. The selected asset can remain the original OGG. The common Code Together repository also has a shared `Sounds/` collection for distributing source clips to adapters.

Join and disconnect sound design follows roster membership. Opening or closing a second adapter on behalf of a developer already in the session is an app presence change. Ping sound accompanies the context marker path, and each event has a preview independent of live membership.

## Scene view interaction

The Scene view puts spatial collaboration on the scene canvas. The drawing toolbar, selectable guides, ping markers, presence robots, sync progress, and the optional Chat/Request overlay each serve a distinct part of that interaction.

### Drawing and guide lifecycle

![Unity Scene view with the drawing toolbar and a completed closed guide highlighted](docs/images/design/scene-guides.png)

| Tool | Interaction |
| --- | --- |
| **Select** | Pick an existing guide without starting a stroke. **Delete Selected** acts on an eligible selected guide. |
| **Line** | Place endpoints to commit a straight guide. |
| **Pencil** | Drag to sample a freehand path. |
| **Spline** | Place control points and finish the active path with Enter. |
| **Oval / Rectangle** | Place a bounded shape on the selected placement plane. |
| **Erase Brush** | Drag across eligible local guides. Scroll to change the brush radius. The cursor ring shows the brush footprint. |
| **Delete All Mine** | Clears guides attributed to the local author in the current scene. |

Escape cancels an in-progress placement. Completed guides are world-space paths. Offline drawing can use the local favorite color. In-session drawing uses the author’s session color. On a capable host, completed guides and edits are relayed to peers in the same saved scene. A user entering that scene receives the retained guide state from the host. Guide sync and scene-object sync have separate lifecycles, so drawing a circle leaves the scene-object revision alone.

### Ping, presence, and overlays

Aim at the scene target and use the configured Context Ping gesture. A collider hit on an eligible layer supplies the point where available, and the fallback uses a view-relative placement. The marker is short-lived, visually identifies the author’s color, and is routed to compatible peers in the same saved scene. The latest same-scene point is available to AI context and the reping control after the marker expires.

Live Scene Presence uses transient remote camera poses. A robot shows where a teammate is looking in the same scene and interpolates pose changes when enabled. It is distinct from the top-bar animation, which summarizes working activity across apps. Scene sync progress appears in the top-middle area when active. The optional Scene view composer can be minimized, combines Chat and Request when both are available, and can show an AI reply briefly after it arrives.

![Three differently positioned and colored live presence robots in the same Unity scene, with scene sync progress visible](docs/images/design/live-scene-presence.png)

*Screenshot Preview stages three teammates hovering at different heights and looking down toward the same area while a scene transfer is in progress.*

![Three staggered robots hovering above a blue guide drawn on the scene](docs/images/design/user-placement.png)

*Manually arranged robot poses show how several teammate viewpoints can frame a marked area.*

![Unity Scene view composer highlighting Minimize, Chat and Request tabs, and the input area](docs/images/design/scene-composer.png)

## Shared settings and state sync

The local coordinator connects each adapter to the same session. It delivers roster, profile, and activity updates back to participating apps. Scene data and AI requests branch at the Unity adapter, where each can use the appropriate state and destination.

```mermaid
flowchart TD
    P["Shared local profile"] --> U["Unity adapter"]
    P --> I["Other local adapter"]
    U <--> C["Local coordinator"]
    I <--> C
    C <--> S["Session host"]
    U <--> A["AI workspace connector"]
```

| Data | Source of truth | Distribution |
| --- | --- | --- |
| Display name and favorite color | Shared local profile | Supported applications on the same machine read the same persisted values. The server receives the active profile fields for the live roster. |
| Effective session color, logical roster, active apps, activity | Shared Perspective session | Session payloads flow to joined apps. Multiple tool connections can contribute to one logical user. |
| Visited and favorite endpoints, remembered address, GUI display options | Shared local profile and local hosting history | Adapters consume the preference keys they support. A saved endpoint conveys no active connection by itself. |
| Drawing and ping preferences, scene sync mode/rate/review | Shared adapter preference store with Unity-specific local values where required | Applicable options can follow the developer across adapters. A Unity layer mask or project asset reference has local semantics. |
| Audio event selection and volume | Shared local preferences and each adapter’s available assets | The preferences map to a playable asset only where a matching file is present. |
| Session settings, roles, bans and admission | Host / Shared Perspective | Host validation and advertised state drive the UI. Moderation state can persist across restarts when configured. |
| Current scene revision, guides, pings and camera poses | Managed host and Unity scene adapter | Project/scene data flows through supported routes. Receivers use the scene identity and apply their own local behavior. |
| AI profiles and model library | Shared local configuration, with active attachments and conversation owned by the workspace connector | Apps attached to the same workspace can reuse agents and the relevant conversation. Credentials and local connector tokens are setup data. |

The main benefit of this split is predictable ownership. A user can change a favorite color on the same machine without broadcasting all personal settings to teammates. The active session still resolves conflicts such as duplicate colors. An adapter presents the shared fields it understands and keeps its application-specific presentation settings meaningful locally.

Portable scalar settings are saved by stable preference key and reread on a short cache interval. Unity can migrate a legacy EditorPrefs value into a shared key where it has a compatible meaning. Fixed height and Unity layer masks illustrate settings that remain editor-specific. Scene state, live roster state, and AI conversation state each have their own update path and authority.

## Intended workflows

### Stage documentation screenshots

Open **Tools → Blue Team Games → Code Together → Screenshot Preview**, then select **Start Preview**. Set the connection state, local role, participant count, and individual activities in the preview window. In a saved scene, choose how many teammates appear together and use **Place Robots in View** to position them around the Scene view pivot. The Scene Sync selector can show an unsupported host, ready controls, a transfer at a chosen percentage, or a pending review. The AI selector can show setup, an off agent, or a ready agent with an example reply. Close the preview or select **Stop Preview** to return to the live adapter.

### First session and a second app

1. Set your profile in **User**. In **Connection**, locate Shared Perspective if setup asks for it.
2. Host locally or use **Join by Address**. A teammate joining for the first time uses the address and, if required, the password.
3. Open a second compatible adapter on your computer and join the existing session. Confirm that one person appears in the roster with two app connections.
4. Use **Recent Connections** on a later visit. Favorite a server you want to keep at the top of your regular workflow.

### Mark and discuss an area

1. Both developers open the matching saved Unity scene. Confirm their location under **Session → Scene → Scene Activity**.
2. Choose a placement plane, mark the area with a Pencil, Oval, or combination of guides, and commit the paths.
3. Ping the point the other developer should look at. Use chat to describe the task while the mark stays in the scene and the last ping remains available as context.
4. A new teammate can join the scene and receive the retained guides from a capable host.

### Share a scene change safely

1. Check who owns scene authority and which sync mode each developer wants.
2. Work on your local objects. When ready, as a non-authority use **Push Changes** to propose your objects.
3. Use review controls where enabled. Watch progress while a sync is active. Inspect the result before doing another transfer.
4. Resolve unavailable dependencies through the normal project workflow. An authorized member can transfer scene authority when the collaboration needs a different source.

### Ask an agent about the scene

1. Connect an AI workspace with **AI Setup** or **Manual Setup**. Set up the provider, model, permissions, and budget.
2. Start the agent and make it primary, or use its nickname to address it specifically.
3. Add useful objects or folders under **Preferred Objects**, mark the area, and ping the exact spot.
4. Send “Explain what’s in the area I circled around the last ping, then suggest how to verify it.” Use **AI Request**, the Scene view **Request** composer, or the AI chat command.
5. Use the same workspace attachment from another compatible app when the same conversation should carry across applications.

## Implementation map

Paths below are relative to the embedded Unity package, `Code Together Unity Adapter/Packages/com.blueteamgames.code-together`.

| Area | Source |
| --- | --- |
| Window, tabs, and visual tokens | `Editor/UI/AdapterWindow.cs`, `Editor/UI/AdapterWindow.uss`, `Editor/UI/AdapterPresence.cs` |
| Local coordinator and session UI | `Editor/UI/LocalCoordinatorClient.cs`, `Editor/UI/LocalCoordinatorProtocol.cs`, `Editor/UI/AdapterServerControls.cs`, `Editor/UI/AdapterSavedConnections.cs`, `Editor/UI/AdapterSessionModeration.cs` |
| Managed host | `Editor/UI/ManagedServer.mjs`, `Editor/UI/ManagedSceneSync.mjs`, `Editor/UI/ManagedSceneGuides.mjs` |
| Drawing, presence, ping, and scene sync | `Editor/Drawing/SceneGuideOverlay.cs`, `Editor/Drawing/SceneViewPresence.cs`, `Editor/Drawing/ScenePingOverlay.cs`, `Editor/Drawing/UnitySceneSync.cs` |
| AI, context and Chat/Request | `Editor/UI/AdapterAiPanel.cs`, `Editor/UI/AgentWorkspaceConnector.cs`, `Editor/UI/SceneViewChatOverlay.cs`, `Editor/Drawing/SceneContextExport.cs` |
| Preferences and audio | `Editor/UI/SharedAdapterSettings.cs`, `Editor/UI/SharedConnectionPreferences.cs`, `Editor/UI/AdapterAudio.cs`, `Editor/Sounds/` |

External implementation references are the [Code Together base repository](https://github.com/KD-Kevin/code-together) and [Shared Perspective](https://github.com/KD-Kevin/Shared-Perspective).
