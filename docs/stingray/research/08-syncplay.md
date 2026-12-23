# Jellyfin SyncPlay: protocol notes for a minimal Roku client

Sources read on 2026-12-22. Server: `jellyfin/jellyfin` tag **v12.4**, which matches the local OpenAPI (`x-jellyfin-version: 12.4.0`). I diffed v12.4 against `master` for every SyncPlay, WebSocket and Session file listed below and found no behavioural difference. The only change on master is that `GetUtcTime` is marked `[Obsolete("Use GetSystemTime")]` (see §4). Clients read: `jellyfin/jellyfin-web` master `src/plugins/syncPlay/core/*`, `jellyfin-apiclient` v1.11.0 `src/apiClient.js`, and `jellyfin-sdk-typescript` master `src/websocket/*` and `src/api.ts`. Runtime: .NET 10 (`global.json`), so I also read `dotnet/runtime` ManagedWebSocket.cs and `dotnet/aspnetcore` WebSocketMiddleware.cs.

Conventions used by everything below:
- **JSON property names are PascalCase.** WebSocket messages are serialized with `JsonDefaults.Options`, which sets no naming policy. HTTP responses use `PascalCaseJsonProfileFormatter`. HTTP request bodies use the MVC defaults, which match names case-insensitively. WebSocket messages *from* the client are parsed by `JsonSerializer.Deserialize<InboundWebSocketMessage<object>>` with `JsonDefaults.Options`, which is **case-sensitive**: send exactly `"MessageType"`.
- **GUIDs** are written as 32 hex characters with no dashes (`JsonGuidConverter.WriteInternal` uses `ToString("N")`). On input, `Guid.Parse` accepts both the N and D forms. One exception: the `GroupLeft` update's `Data` is `GroupId.ToString()`, so it uses the dashed D form.
- **Enums** are serialized as strings: `"SyncPlayCommand"`, `"Unpause"`, `"PlayQueue"` and so on.
- **DateTimes** are UTC with a trailing `Z`. When the milliseconds are 0, Jellyfin's `JsonDateTimeConverter` writes `yyyy-MM-ddTHH:mm:ss.fffffffZ` (7 digits). Otherwise System.Text.Json writes a fraction of **1 to 7 digits with trailing zeros trimmed** (`JsonWriterHelper.TrimDateTimeOffset`). Parse the fraction generically.
- **Ticks** are units of 100 ns: 10,000 ticks = 1 ms, 10,000,000 ticks = 1 s.

---

## 1. WebSocket

### Is it required? Yes, confirmed.
- All SyncPlay output goes through `SessionManager.SendSyncPlayGroupUpdate` and `SendSyncPlayCommand`, which call `SendMessageToSession`. That function loops over `session.SessionControllers` and calls `controller.SendMessage(...)`. Nothing is queued or stored.
- The only `ISessionController` implementation in the server is `WebSocketController` (`Emby.Server.Implementations/Session/WebSocketController.cs`). Its `SendMessage` returns `Task.CompletedTask` when no socket is open, so the message is silently dropped.
- No HTTP endpoint exposes the play queue or the commands. `GET /SyncPlay/List` and `GET /SyncPlay/{id}` return only a `GroupInfoDto` (GroupId, GroupName, State, Participants, LastUpdatedAt). There is no `PlaylistItemId`, no `When` and no position, so polling cannot drive playback.
- The socket's lifetime also controls group membership. When the last socket of a session closes, `WebSocketController.OnConnectionClosed` calls `SessionManager.CloseIfNeededAsync`, which raises `OnSessionEnded`. `SyncPlayManager.OnSessionEnded` then calls `LeaveGroup`. **If the socket drops, the client leaves the group.**

### URL, auth and headers
- **Any path works.** `WebSocketHandlerMiddleware.Invoke` only checks `httpContext.WebSockets.IsWebSocketRequest` and never looks at the path. Use `/socket`, as the SDK does (`WEBSOCKET_URL_PATH = 'socket'`), with the server's BaseUrl prefix if one is configured.
- Auth runs in `WebSocketManager.WebSocketRequestHandler` through `_authService.Authenticate`, which uses `AuthorizationContext.GetAuthorizationInfoFromDictionary`. A token is accepted from, in order:
  1. The `Authorization: MediaBrowser Client="..", Device="..", DeviceId="..", Version="..", Token=".."` header. **Recommended:** you write the handshake yourself, so send the same header you use for HTTP.
  2. The `X-Emby-Token` or `X-MediaBrowser-Token` header, **only if `EnableLegacyAuthorization`**.
  3. The query parameter **`ApiKey=<token>`**, which is always accepted. Current jellyfin-web uses this through the SDK: `api.ts` builds `getUri('socket', { ApiKey: token })`.
  4. The query parameter `api_key=<token>`, **only if `EnableLegacyAuthorization`**. On 12.4 that flag defaults to false, and migration `20260531160000_DisableLegacyAuthorization` forces it to false. The old `jellyfin-apiclient` 1.11 `openWebSocket()` still sends `?api_key=...&deviceId=...`. **Do not use `api_key`.**
- **The `deviceId` query parameter is never read** by `AuthorizationContext`. When the header gives no DeviceId or Client, the server fills them from the token's device record (`device.DeviceId`, `device.AppName`). The session is then found with `RequestHelpers.GetSession`, which calls `LogSessionActivity(Client, Version, DeviceId, Device, ip, user)`, keyed by Client+DeviceId+UserId. **The WebSocket and your HTTP calls must resolve to the same Client and DeviceId,** or they become two sessions. The group updates then go to the socket's session while your `/SyncPlay/*` POSTs act on the other one. Sending the identical `Authorization` header on both avoids this.
- If the request is unauthenticated, the server throws `SecurityException("Token is required")` before `AcceptWebSocketAsync`, so the upgrade is refused. I believe `ExceptionMiddleware` turns this into a 401 but did not verify the exact status.
- Handshake checks (`WebSocketMiddleware.CheckSupportedWebSocketRequest`): the method must be `GET`, `Upgrade` must contain `websocket`, `Connection` must contain `Upgrade`, `Sec-WebSocket-Version: 13` must be present, and `Sec-WebSocket-Key` must be base64 of exactly 16 bytes. No subprotocol is needed.

Example handshake to write on `roStreamSocket` (plain HTTP port, for example 8096; roStreamSocket has no TLS, so an HTTPS-only reverse proxy will not work):
```
GET /socket HTTP/1.1
Host: 192.168.1.10:8096
Upgrade: websocket
Connection: Upgrade
Sec-WebSocket-Version: 13
Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==
Authorization: MediaBrowser Client="Jellyfin Roku", Device="Roku", DeviceId="abc123", Version="1.0.0", Token="<accessToken>"

```
Expect `HTTP/1.1 101 Switching Protocols` and then the frames.

### Messages
Server to client envelope (`OutboundWebSocketMessage<T>`):
```json
{"MessageType":"SyncPlayGroupUpdate","MessageId":"5f0c...32hex","Data":{...}}
```
`MessageId` is a fresh GUID per send (`SessionManager.SendMessageToSession`). A message without data, such as the KeepAlive reply, has no `Data` key because of `DefaultIgnoreCondition = WhenWritingNull`.

Client to server: `{"MessageType":"KeepAlive"}`. **This is the only message a SyncPlay client needs to send over the socket.** All SyncPlay actions go over HTTP POST. `SessionsStart` and similar only subscribe to admin dashboard feeds (`SUBSCRIPTION_REGISTRY` in the SDK). Do not send them.

### Keep-alive (`SessionWebSocketListener`)
- On connect, the server immediately sends `{"MessageType":"ForceKeepAlive","Data":60,"MessageId":"..."}`. `Data` is `WebSocketLostTimeout`, 60 seconds.
- `LastKeepAliveDate` is updated **only** when the client sends a `KeepAlive` message (`WebSocketConnection.SendKeepAliveResponse`). Other traffic does not count, and neither do WebSocket ping frames. The server answers each KeepAlive with `{"MessageType":"KeepAlive","MessageId":"..."}`.
- A watchdog runs every 12 seconds (60 × 0.2). If 45 to 60 seconds have passed since the last KeepAlive, it sends `ForceKeepAlive`. At 60 seconds or more, it declares the socket lost and disposes it, which ends the session and leaves the group.
- The client behaviour, both in jellyfin-web (`scheduleKeepAlive`, `websocket-service.ts`) and as documented in `ForceKeepAliveMessage.cs`: on `ForceKeepAlive`, send `KeepAlive` right away and then every `Data/2` seconds, which is **every 30 seconds**.

Other `MessageType`s will also arrive (`UserDataChanged`, `Play`, `Playstate`, `GeneralCommand`, `LibraryChanged`, `RefreshProgress` and others). Ignore the ones you don't handle.

---

## 2. Happy-path HTTP sequence

Every call is under `/SyncPlay/*`, carries the normal `Authorization` header, and uses `Content-Type: application/json` when there is a body. The controller class is `[Authorize(Policy = SyncPlayHasAccess)]`. The policies are in `SyncPlayAccessHandler`:
- `New` needs the user's `SyncPlayAccess == CreateAndJoinGroups`.
- `Join`, `List` and `{id}` need CreateAndJoinGroups or JoinGroups.
- The playback endpoints need `IsInGroup`, which is checked **per user**, not per session (`SyncPlayManager.IsUserActive`). If the session itself is not in a group, the server returns 204 and sends `NotInGroup` over the socket.
- `/SyncPlay/Ping` needs only HasAccess.

**Every playback POST returns 204, and the effects arrive over the socket.** `Group.SendGroupUpdate` and `SendCommand` are fire-and-forget, so socket messages can arrive before or after the HTTP response.

### (0) Before anything else: open the socket and start time sync (§4).

### (a) Create a group
`POST /SyncPlay/New` with body `{"GroupName":"Living room"}` (max 200 characters, trimmed). The response is 200 with a `GroupInfoDto`. Over the socket (`Group.CreateGroup`):
1. `GroupJoined` to you.
2. If your session reports nothing playing, the group starts **Idle**, and `IdleGroupState.SessionJoined` sends you a **`Stop` command**. Ignore it if you aren't playing.
3. If your session reports a now-playing item through `/Sessions/Playing`, the group adopts `session.NowPlayingQueue` and `PositionTicks` and enters **Waiting**. You then get a `PlayQueue` update (`NewPlaylist`) and must reply with `Ready`.

Creating a group while you are in another one leaves the old group first.

### (b) Join an existing group
1. `GET /SyncPlay/List` returns `GroupInfoDto[]`.
2. `POST /SyncPlay/Join` with body `{"GroupId":"<32hex>"}` returns 204. Over the socket (`Group.SessionJoin`):
   - `GroupJoined` to you, and `UserJoined` (Data = your user name) to the others.
   - If the group is **Idle**: a `Stop` command to you.
   - If the group is **Playing or Paused**: it switches to Waiting (`WaitingGroupState.SessionJoined`). You get `PlayQueue` with `Reason:"NewPlaylist"`, `IsPlaying:false` and `StartPositionTicks` set to the frozen group position. You are marked buffering, and every other ready member gets a **`Pause`** command.
3. Load `Playlist[PlayingItemIndex].ItemId` at `StartPositionTicks`, pause as soon as it starts, then send `Ready` (d). When everyone is ready, the server sends `Unpause` to the whole group.

Other outcomes:
- The group does not exist: you get the update `GroupDoesNotExist` (GroupId all zeros).
- You lack access to an item in the queue: you get the update `LibraryAccessDenied`.
- Joining the group you are already in: the session is restored.

### (c) Start playing an item for the group
`POST /SyncPlay/SetNewQueue` with body (`PlayRequestDto`):
```json
{"PlayingQueue":["<itemId 32hex>","<itemId2>"],"PlayingItemPosition":0,"StartPositionTicks":0}
```
- `PlayingQueue` holds **library item ids**.
- `PlayingItemPosition` is a 0-based index into `PlayingQueue`.
- `StartPositionTicks` is the resume point.

The web client expands folders and series into playable item ids first (`Controller.play` calls `Helper.translateItemsForPlayback`). The request is rejected silently, with the state rolled back and only a server log line, if the queue is empty, the index is out of range, or any participant can't see an item (`Group.SetPlayQueue`, `AllUsersHaveAccessToQueue`).

On success (`WaitingGroupState.HandleRequest(PlayGroupRequest)`), the group goes to Waiting with `ResumePlaying=true`. **Every** member, including the sender, gets `PlayQueue` with `Reason:"NewPlaylist"`, and every member is marked buffering. Each client loads the item, pauses, and sends `Ready`. When the last one is ready, the server sends `Unpause` to all with `When` in the future.

From Idle, `POST /SyncPlay/Unpause` also starts the current queue from position 0 (`WaitingGroupState` Unpause with prevState Idle).

### (d) Buffering and Ready
`POST /SyncPlay/Buffering` and `POST /SyncPlay/Ready` take the same body (`BufferRequestDto` / `ReadyRequestDto`):
```json
{"When":"2026-12-22T19:04:05.123Z","PositionTicks":123450000,"IsPlaying":false,"PlaylistItemId":"<32hex PlaylistItemId>"}
```
| Field | Meaning |
|---|---|
| `When` | **Server-clock** time at which `PositionTicks` was sampled. Compute it as local now + time offset; web uses `localDateToRemote(new Date()).toISOString()`. Send ISO 8601 UTC with `Z`. |
| `PositionTicks` | Current player position in ticks (seconds × 10,000,000). |
| `IsPlaying` | Whether the local player is actually playing right now. Web sends Ready after `localPause()`, so this is usually `false`. |
| `PlaylistItemId` | The **PlaylistItemId** (not the ItemId) of the entry you have loaded, taken from the last PlayQueue update. |

How the server uses them (`WaitingGroupState.HandleRequest(ReadyGroupRequest)`):
- **Wrong `PlaylistItemId`:** you get a `PlayQueue` (`SetCurrentItem`) update and stay "buffering". The same happens for Buffering.
- **Elapsed time:** `elapsed = serverNow - When`. It is used only if `IsPlaying` is true and `|elapsed| ≤ 2000 ms` (`TimeSyncOffset`); otherwise it is zeroed. The client position is then `PositionTicks + elapsed`.
- **Position check:** `delay = groupPosition - clientPosition`. The tolerance is **500 ms** (`MaxPlaybackOffset`), or 60 s (`MaxCatchUpOffset`) when `IsPlaying` is true and the group did not just jump position. If the client is outside the tolerance, it is still treated as buffering and gets a **`Seek`** command (to CurrentSession) back at the group position.
- **Others still buffering:** you get `Pause` with `When = now + delay`.
- **All ready and resuming:** `Unpause` goes to the whole group with `When = now + max(delay, 2 × highestPing)` (minimum 500 ms, `DefaultPing`), and the group switches to Playing.
- **All ready and not resuming** (a Pause was requested while waiting): `Pause` goes to all and the group switches to Paused.

When to send them, following web's `PlaybackCore.onBuffering` and `onReady`:
- **Buffering:** when the Roku Video node goes to `buffering` mid-playback. If the group is Playing, it switches to Waiting and every ready member gets `Pause` (`AllReady`).
- **Ready:** after loading media for a PlayQueue update, after carrying out a `Seek` command (seek, wait for it to buffer, pause, then send Ready with `IsPlaying:false`), and when mid-play buffering ends.

### (e) Pause, Unpause, Seek
- `POST /SyncPlay/Pause` with no body: the server sends `Pause` to all, with `When = LastActivity` and `PositionTicks` set to the computed group position. Web also pauses locally right away.
- `POST /SyncPlay/Unpause` with no body: `Unpause` goes to all with `When = now + max(2 × highestPing, 500 ms)`. In the Waiting state this **forces** a start and ignores members that aren't ready.
- `POST /SyncPlay/Seek` with body `{"PositionTicks":6000000000}` (clamped to `[0, RunTimeTicks]`): the group goes to Waiting, everyone gets `Seek`, everyone is marked buffering, and each client must send Ready after seeking. If the group was Playing it resumes once all are ready; if Paused it stays paused.
- `POST /SyncPlay/Stop` with no body: the group goes Idle and everyone gets `Stop`.
- Also available: `NextItem` and `PreviousItem` (body `{"PlaylistItemId":"<current>"}`, ignored if the id isn't the current one), `SetPlaylistItem` (`{"PlaylistItemId":..}`), `Queue` (`{"ItemIds":[..],"Mode":"Queue"|"QueueNext"}`), `RemoveFromPlaylist`, `MovePlaylistItem`, `SetRepeatMode` and `SetShuffleMode`.
- `POST /SyncPlay/Ping` with body `{"Ping":<ms>}`: send the measured one-way latency after each time sync, as web does in `Manager.init` on `time-sync-server-update`. It is clamped to 0..10000 and used for the unpause lead time.

### (f) Leave
`POST /SyncPlay/Leave` with no body returns 204. You get `GroupLeft` (Data = GroupId string, D format), and the others get `UserLeft` (Data = user name). If you were the member the group was waiting on, it resumes or pauses without you (`WaitingGroupState.SessionLeaving`). An empty group is deleted. If you weren't in a group, you get `NotInGroup`. Closing the socket, or missing KeepAlives for 60 s, has the same effect as Leave.

---

## 3. Incoming message shapes and what to do

### `SyncPlayGroupUpdate`
`Data` is `GroupUpdate<T>` = `{"GroupId":"32hex","Type":"<GroupUpdateType>","Data":<T>}`.

| Type | Inner `Data` | Client action |
|---|---|---|
| `GroupJoined` | `GroupInfoDto`: `{"GroupId","GroupName","State":"Idle/Waiting/Paused/Playing","Participants":["user",..],"LastUpdatedAt":"..Z"}` | Enter SyncPlay mode. Store `LastUpdatedAt` as `syncPlayEnabledAt`; web drops commands whose `EmittedAt` is earlier than this. Force a time sync burst. Hold back commands until the first time sync completes (web keeps only the latest one, in `queuedCommand`). |
| `UserJoined` / `UserLeft` | `"userName"` string | Update the participant list and show a toast. |
| `GroupLeft` | group id string (D format) | Leave SyncPlay mode. |
| `NotInGroup` | `""` | Leave SyncPlay mode. |
| `GroupDoesNotExist` | `""` (GroupId all zeros) | Show an error. |
| `LibraryAccessDenied` | `""` | Show an error. |
| `StateUpdate` | `{"State":"Waiting/Paused/Playing/Idle","Reason":"<PlaybackRequestType>"}` | Informational only (UI). Reasons: Play, SetPlaylistItem, RemoveFromPlaylist, MovePlaylistItem, Queue, Unpause, Pause, Stop, Seek, Buffer, Ready, NextItem, PreviousItem, SetRepeatMode, SetShuffleMode, Ping, IgnoreWait. |
| `PlayQueue` | `PlayQueueUpdate`, see below | Decides what to play. |

The `SyncPlayIsDisabled`, `CreateGroupDenied`, `JoinGroupDenied` and `GroupUpdate` cases in web's `Manager.processGroupUpdate` are not in 12.4's `GroupUpdateType` enum.

`PlayQueueUpdate`:
```json
{"Reason":"NewPlaylist","LastUpdate":"2026-12-22T19:04:05.1234567Z",
 "Playlist":[{"ItemId":"a1b2..32hex","PlaylistItemId":"9f8e..32hex"}],
 "PlayingItemIndex":0,"StartPositionTicks":0,"IsPlaying":false,
 "ShuffleMode":"Sorted","RepeatMode":"RepeatNone"}
```
- **`PlaylistItemId` and `ItemId`:** `SyncPlayQueueItem.PlaylistItemId` is a server-generated `Guid.NewGuid()` for each queue *entry*. `ItemId` is the library item to stream. The same movie queued twice has two PlaylistItemIds. Stream `ItemId`. Use `PlaylistItemId` in Ready, Buffering, NextItem, PreviousItem and SetPlaylistItem, and match it against `SyncPlayCommand.PlaylistItemId`.
- `PlayingItemIndex` is -1 when nothing is current. The list is already in shuffled order when shuffle is on.
- `StartPositionTicks`: when `IsPlaying` is true, the server has already added the time elapsed up to the moment it sent the update (`Group.GetPlayQueueUpdate`). Web adds the elapsed time since `LastUpdate` a second time (`QueueCore.startPlayback` calls `estimateCurrentTicks`), and the server's Seek correction fixes the result. A simpler choice is to start at `StartPositionTicks` and let the Ready check correct it.
- Ignore updates whose `LastUpdate` is ≤ the last one applied (`QueueCore.updatePlayQueue`).
- Actions by `Reason` (`QueueCore.updatePlayQueue`):
  - `NewPlaylist`: load and play the item, pause it on start, and send Ready with `IsPlaying:false` (`scheduleReadyRequestOnPlaybackStart`).
  - `SetCurrentItem`, `NextItem`, `PreviousItem`: switch to the new current entry, then pause and send Ready.
  - `RemoveItems`: same as above, but only if the current entry changed.
  - `MoveItem`, `Queue`, `QueueNext`, `RepeatMode`, `ShuffleMode`: update the local queue only.

### `SyncPlayCommand`
`Data` is `SendCommand`:
```json
{"GroupId":"32hex","PlaylistItemId":"32hex","When":"2026-12-22T19:04:06.0123456Z",
 "PositionTicks":123450000,"Command":"Unpause","EmittedAt":"2026-12-22T19:04:05.5123456Z"}
```
- `Command` is one of `Unpause`, `Pause`, `Stop`, `Seek`.
- `When` is the server time at which to act. It normally comes from `Group.LastActivity`, which for Unpause is set in the future.
- `EmittedAt` is the server time the command was created.
- `PositionTicks` is the group position at `When`. It is nullable in the schema but always set by `Group.NewSyncPlayCommand`.

Before acting, check two things (`Manager.processCommand`):
1. Drop the command if `EmittedAt` is earlier than `syncPlayEnabledAt`.
2. Drop it if `PlaylistItemId` differs from your current entry, unless the command is `Stop`.

Convert `When` to local time as `whenLocal = When - offset`, where offset = server - local. Then (`PlaybackCore.schedule*`):
- **Unpause:**
  - If `whenLocal` is in the future: seek to `PositionTicks` if you are ahead by more than 400 ms, then start playing at `whenLocal`.
  - If it is already past: start playing and seek to `PositionTicks + (serverNow - When)`.
- **Pause:** at `whenLocal` (or right away if past), pause, then seek to `PositionTicks`.
- **Seek:** at `whenLocal`, seek to `PositionTicks`. When the player is ready, pause and send **Ready** (`IsPlaying:false`). Web's 30 s wait (`WaitForEventDefaultTimeout`) only governs the client's own fallback.
- **Stop:** at `whenLocal`, stop local playback.
- **Duplicates:** if a command has the same When, PositionTicks, Command and PlaylistItemId as the last one, re-check the player state instead of re-scheduling (`applyCommand`).

Optional drift correction while playing (web `syncPlaybackTime`, **off by default**): `serverPos = cmd.PositionTicks + (serverNow - cmd.When)`. Seek if the drift is 400 ms or more.

---

## 4. Time sync (jellyfin-web `timeSync/TimeSync.js`, `TimeSyncServer.js`)
- **Endpoint:** `GET /GetUtcTime`, which is anonymous. Web calls the path `GetUTCTime`, and ASP.NET routing is case-insensitive. The response is `{"RequestReceptionTime":"..Z","ResponseTransmissionTime":"..Z"}`. Both values are `DateTime.UtcNow`, taken at the start and end of `TimeSyncController.GetUtcTime`.
  - On master (after 12.4) this endpoint is marked `[Obsolete("Use GetSystemTime")]`. The replacement is `GET /System/Time`, returning `{"ReceiveTime","RespondTime"}`. 12.4's OpenAPI does not have `/System/Time` yet. Code for `/GetUtcTime` now and plan a fallback.
- **One measurement:** record t0 = local time the request was sent, t1 = RequestReceptionTime, t2 = ResponseTransmissionTime, t3 = local time the response was received. Then:
  - `offset = ((t1 - t0) + (t2 - t3)) / 2`, which is server minus local, in ms.
  - `delay = (t3 - t0) - (t2 - t1)`.
  - `ping = round(delay / 2)`.
- **Choosing the offset:** keep the last **8** measurements and use the offset of the one with the **smallest delay**.
- **Schedule:** poll every **1 s** until the first 4 responses have arrived, then every **60 s**. Restart the burst (`forceUpdate`) on GroupJoined.
- **Conversions:** `local = remote - offset` and `remote = local + offset`. Web also adds a user-set `extraTimeOffset` (default 0).
- **Ping:** after each measurement, while in a group, send `POST /SyncPlay/Ping {"Ping": ping}`.
- **Format sent by web:** `Date.toISOString()`, for example `2026-12-22T19:04:05.123Z`. The server parses `When` with `Utf8JsonReader.GetDateTime()`. Always include `Z`. An offset like `+01:00` makes it a Local-kind DateTime, and an unzoned value works only by accident.
- **Format sent by the server:** see Conventions (1 to 7 fractional digits, `Z`). Roku tip: parse it by hand into epoch ms (roDateTime + fraction), because I did not verify that `roDateTime.FromISO8601String` keeps fractions.

---

## 5. If a client never sends Ready
- The group waits **at most 30 s.** `Group.DefaultGroupWaitTimeout = 30000` ms, checked every 1 s by `SyncPlayManager.OnGroupWaitTimerTick` and handled in `Group.HandleGroupWaitTimeout`.
  - The deadline starts when the group enters a waiting period with buffering members (`UpdateGroupWaitDeadline`). It is **not** pushed back by repeated Buffering reports, and `SetAllBuffering(true)` starts a new period.
  - On timeout with `ResumePlaying`, the server acts as if it received a forced `Unpause`: everyone is marked ready, the group switches to `PlayingGroupState{IgnoreBuffering=true}`, and `Unpause` goes to all. Buffering requests are ignored until the next state change.
  - On timeout without ResumePlaying, everyone is marked ready, the group goes to Paused, and `Pause` plus a `StateUpdate` go to all.
- **`POST /SyncPlay/SetIgnoreWait {"IgnoreWait":true}`** excludes this session from `IsBuffering()`. If no one else is buffering, the group resumes or pauses right away (`WaitingGroupState.HandleRequest(IgnoreWaitGroupRequest)`). Web sends `true` on `haltGroupPlayback` (the user stopped playback, or the media failed to start within 30 s) and `false` on `followGroupPlayback`.
- Any member can send `Unpause` while Waiting to force a start.
- **Other server timeouts:**
  - WebSocket lost after 60 s without KeepAlive, which also leaves the group (§1).
  - Ready's `When` is ignored if more than 2 s away from server now.
  - Ping is clamped to 10 s.
  - The unpause lead is at least 500 ms.

---

## 6. Notes for a raw RFC 6455 client (ASP.NET Core on .NET 10)
- **Masking:** server frames are **unmasked**. If a client receives a masked frame, ManagedWebSocket treats it as an error (`net_Websockets_ClientReceivedMaskedFrame`). **Client frames MUST be masked**: an unmasked frame from the client makes the server fail the connection (`net_Websockets_ServerReceivedUnmaskedFrame` in `ManagedWebSocket.TryParseMessageHeaderFromReceiveBuffer`). Use a random 4-byte key per frame.
- **Compression:** **permessage-deflate is never negotiated.** Jellyfin calls `context.WebSockets.AcceptWebSocketAsync()` with no `WebSocketAcceptContext`, so `DangerousEnableCompression` stays false (`WebSocketMiddleware`, `enableCompression = false`). Don't send `Sec-WebSocket-Extensions`. If you send it anyway, the server ignores it. RSV bits will always be 0.
- **Ping/pong:** Jellyfin calls `UseWebSockets()` with no options, so `KeepAliveInterval` is 2 min and `KeepAliveTimeout` is infinite. The result is the "Unsolicited Pong" strategy: **every 2 min the server sends a Pong frame (opcode 0xA) nobody asked for. Read and discard it.** The server never sends Ping frames. If the client sends a Ping, the server replies with a Pong (`HandleReceivedPingPongAsync`), but **that does not count as a Jellyfin KeepAlive.** Send the JSON KeepAlive text message.
- **Framing:** each `WebSocketConnection.SendAsync` is one `_socket.SendAsync(json, Text, endOfMessage: true)` call, so expect one FIN text frame (opcode 0x1) per JSON message. Still handle continuation frames (0x0) to be safe.
  - Handle all three payload length forms: 7-bit, 16-bit (126) and 64-bit (127). `PlayQueue` updates with long queues, or `Sessions` and `LibraryChanged` messages, can exceed 125 bytes, or 64 KiB in rare cases.
  - Frames can be split across TCP reads, and several frames can arrive in one read, so buffer accordingly.
- **Close:** when the client sends a Close frame (0x8, masked), the server's receive loop exits and the server replies with Close NormalClosure (1000) and raises `Closed`. That ends the session and leaves the group.
- **Message size:** the server's receive pipe has no hard size limit (`WebSocketConnection.ReceiveAsync`), but the client only ever sends a tiny KeepAlive.
- **Plain TCP only:** `roStreamSocket` has no TLS, so connect to Jellyfin's HTTP port directly. If a reverse proxy is in the path, it must forward `Upgrade`/`Connection` and must be plain HTTP.

---

## Not verified / caveats
- The exact HTTP status for a failed WebSocket auth (probably 401 via `ExceptionMiddleware`).
- Whether jellyfin-web code that still uses `jellyfin-apiclient`'s `openWebSocket()` (which sends `api_key`) is reached at all on 12.4. Current web subscribes to SyncPlay messages through the SDK socket (`serverNotifications.js` → `apiClient._sdk.subscribe`), which uses `ApiKey`.
- Whether Roku's `roDateTime.FromISO8601String` handles 7-digit fractions. Not tested.
- None of this has been tested against the live server. Everything comes from reading the source.
