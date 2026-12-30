# Gateway T4 re-verification: S16-S17 after `c68e4ab`

Worktree `.worktrees/w-agentperm`, HEAD `478e632` (fix `c68e4ab`), reviewed read-only against
`odd/tasks/agent-gateway.md` S16-S17 and the previous report `odd/tasks/agent-gateway-t4-verify.md` (D1-D8).
Nothing was built, run or connected; no MIDI was opened; no git state was changed.

## Verdicts

| Spec / item | Verdict | Summary |
|---|---|---|
| S16 grant authenticity (D1) | **FAIL** | No file is trusted any more, but the peer check accepts **any executable named `GP200 Mac` with a file named `GP200 Mac.dll` next to it** under user-writable roots. A same-user agent can serve its own grant in a few shell commands (R1). Also bypassable with the genuine app host (R2). |
| S16 fail closed on anomalies (missing dir/socket, wrong uid, no pid, timeout, bad/oversized JSON, invalid grant, exceptions) | **pass** | `AgentGrantClient.FetchAsync` returns a refusal on every path; catch-all except OOM |
| S16 agent cannot create/extend a grant through a **gateway tool** | **pass** | no tool creates sockets, directories or executables; `read_slot` writes only `CreateNew` `.prst` inside home |
| S16 never-skipped list | **pass** | undo / upload_snaptone have no group; IR overwrite, upload_snaptone and (D2) `write_preset` with unreadable scenes are `undoable: false` -> dialog |
| S16 every touched slot covered | **pass** | unchanged: swap/move/rename pass all slots; re-checked before the write |
| S16 app side | **pass** (notes R5, R6) | grant in memory only; socket closed on off/close; legacy file and dead socket removed at startup; no pedal while on |
| S16 journal "aprobado por permiso" | **pass** | `GatewayTools.Grant.cs:46` |
| S17 50 s budget, cancel/timeout never writes | **pass** | budget from arrival (D5), cancel checked before the write |
| S1-S15 safety model for the changed path | **pass** | order validate -> journal -> approval -> re-read -> grant re-check -> write -> readback unchanged |

## Previous defects

| ID | Status | Evidence |
|---|---|---|
| D1 forgeable grant | **NOT FIXED** (narrowed) | File authority removed (`AgentGrantChannel.cs` header, `AgentMode.cs:60-67` deletes the legacy file). But identity = path name only: `AgentGrantChannel.cs` `AppHostIdentity.Problem(string?, roots)` (~l.276-284) checks file name, a sibling `.dll` that merely `File.Exists`, and a prefix in `AllowedRoots` (~l.255-266) which includes `<repo>/Mac/bin/` and `~/Applications/GP200 Mac.app/Contents/MacOS/`, both writable by the agent's user. See R1/R2. |
| D2 write_preset destroying unreadable scenes | fixed | `GatewayTools.cs:715-716` `undoable = !(scenesUnknown && SceneOnly is null)`; bank ops warn (`Library.cs:118-119`) -> `warned` -> dialog |
| D3 warnings unseen with a grant | fixed | `GatewayTools.Grant.cs:34-35` `NotForGrant(..., warned)`; `GatewayTools.cs:718`, `Guarded.cs:55` pass `warned` |
| D4 grant checked once | fixed | `GatewayTools.cs:758-759`, `Guarded.cs:82-83` `GrantWithdrawnAsync` right before `MarkWriting`; refusal -> journal `cancelada`, nothing sent. A socket timeout there also refuses (fail closed). |
| D5 50 s per dialog | fixed | `GatewayTools.cs:111,116` arrival timestamp taken before `one.WaitAsync()`; `Grant.cs:31,52-54` dialog gets `min(left, Seconds)`, `< 5 s` -> Refused without dialog. Write+readback still run after the budget (documented in `NotApproved`). |
| D6 file mode / tmp name | fixed (moot) | no file; dir 0700 `PrepareDirectory`, socket 0600 after bind |
| D7 start-time compare | fixed | removed |
| D8 two app instances | fixed | `AgentGrantServer.Start` refuses when `Serving(path)` (small TOCTOU between `Serving`, `Delete`, `Bind`: availability only) |

## Defects

### R1 (HIGH, security, S16 / risk item 2) Any same-user process can impersonate the app with a renamed binary

- Evidence: `Mac/Device/AgentGrantChannel.cs` `AppHostIdentity.Problem` (~l.276-284): accepts when
  `Path.GetFileName(full) == "GP200 Mac"`, `File.Exists(<dir>/GP200 Mac.dll)` and `full` starts with an allowed root.
  No content hash, code signature, team id, file owner, or check that the dll is the one the process actually loaded.
  `AllowedRoots` (~l.255-266) includes `<repo>/Mac/bin/` and `$HOME/Applications/GP200 Mac.app/Contents/MacOS/`.
  `DirectoryProblem` (~l.33-41) only checks the dir exists, is not a link and is 0700; the agent can create it itself
  (`mkdir -m 700`) when the app is not running, or bind in it when the app runs with the mode off (dir already 0700).
- Exploit (the Pi agent has `bash`, same uid; ~5 commands, no rebuild, no app running):
  1. `mkdir -p "<repo>/Mac/bin/x" && cp /usr/bin/nc "<repo>/Mac/bin/x/GP200 Mac" && touch "<repo>/Mac/bin/x/GP200 Mac.dll"`
     (or `cc` a 10-line socket server, or any interpreter copy; `~/Applications/GP200 Mac.app/Contents/MacOS/` works too).
  2. `mkdir -m 700 -p "~/Library/Application Support/GP200 Replica/agent"`
  3. serve `{"Version":1,"Actions":[...all...],"Slots":[{"From":0,"To":255}],...}` on `agent/grant.sock` in a loop
     with the renamed binary (e.g. `nc -lU`).
  The gateway sees uid = user (`PeerCredentials.Uid`), pid = that process, `proc_pidpath` = `<repo>/Mac/bin/x/GP200 Mac`
  -> accepted -> every grant-eligible write (write_preset, edit, swap/move, settings, footswitch, IR into empty slots)
  skips the human dialog and is journaled "aprobado por permiso". This is the same outcome as the original D1.
- Tests miss it: `AgentGrantTests` only check that the dotnet test host is rejected (l.137, l.215) and pure path
  strings; no test with a foreign executable copied into an allowed root.

### R2 (HIGH, security) The genuine app host can be hijacked without rebuilding

- The accepted host is the unsigned, non-hardened .NET apphost in a user-writable folder. Same-user code can run it
  with `DOTNET_STARTUP_HOOKS=/tmp/hook.dll` (startup hooks are enabled unless
  `System.StartupHookProvider.IsSupported=false`; not set in `Mac/Gp200.Mac.csproj`), `DYLD_INSERT_LIBRARIES`
  (no hardened runtime), a modified `GP200 Mac.runtimeconfig.json`/`deps.json`, or simply a replaced
  `GP200 Mac.dll` / `dotnet build` of edited sources. The hook binds `grant.sock` and serves any grant; `proc_pidpath`
  still names the legitimate apphost. The L17 "remaining limitation" mentions only rebuild/replace in place; the
  env-var/injection routes need no file change in the repo.
- Fix direction for R1+R2 (pick one; partial measures do not close it against same-user code):
  1. Ship the app signed with Hardened Runtime in root-owned `/Applications` only; drop `<repo>/Mac/bin/` and
     `~/Applications` from the roots; get the peer's audit token (`LOCAL_PEERTOKEN`) and validate it with
     `SecCodeCopyGuestWithAttributes` + `SecCodeCheckValidity` against a designated requirement (team id / cdhash);
     disable startup hooks in the runtimeconfig (sealed by the signature). Dev builds then never grant (dialog).
  2. Or put the human back in the loop per session: the app shows a one-time code / the gateway shows a native
     dialog once per mode activation, so possession of the socket alone is never enough.
  Until then, S16 must stay documented as "convenience, not a security boundary against the agent", or disabled.

### R3 (MEDIUM) Peer pid race / pid reuse between LOCAL_PEERPID and proc_pidpath

- `FetchAsync` reads `PeerCredentials.Pid` then `AppHostIdentity.Problem(pid)` -> `proc_pidpath(pid)`; the grant bytes are
  read afterwards. `LOCAL_PEERPID` is the socket's last-owner pid, not an identity bound to the process lifetime; if the
  serving process exits and the pid is reused by an app host in between, the check passes on the new process while the
  bytes come from the old socket buffer (data already queued survives). Hard to win on macOS but not impossible.
- Fix: use `LOCAL_PEERTOKEN` (audit_token_t, includes pid version) and `proc_pidpath_audittoken` / SecCode by audit
  token; read the grant first, then verify the token; reject if the token's pidversion changed.

### R4 (LOW) Directory owner not checked

- `DirectoryProblem` checks mode 0700 and link, not `st_uid == geteuid()` nor the parent. Not exploitable beyond R1
  (same user), but a directory created by another uid with 0700 would pass the mode check; add `lstat` owner check.

### R5 (LOW) Start-up of agent mode: TOCTOU and untranslated text

- `AgentGrantServer.Start`: `Serving` -> `File.Delete` -> `Bind` is not atomic; two instances starting together can
  delete each other's socket (availability only).
- `EditorWindow.Agents.cs:57` appends `error.Message` (Spanish exception text such as "otra app GP200 ya tiene el modo
  agente activo") to a `MacText.T` prefix, so in English UI that part stays Spanish. Translate known messages.

### R6 (INFO) Pedal released before the mode is confirmed

- `EditorWindow.Agents.cs:52` releases the lock before `Agents.Start`; if Start fails the app is disconnected without
  the mode. Harmless (no write), the user reconnects.

## S1-S15 spot checks (unchanged by `c68e4ab`)

1. S3 dialog: only `exit 0` + `button returned:Aplicar` + `gave up:false` approves (`Gateway/Approval.cs`);
   timeout/missing osascript/exception -> false; budget now from arrival. Order unchanged; readback mismatch -> failure.
2. Validation and firmware-catalog checks, `read_slot` home containment, AppleScript escaping: unchanged.
3. Undo: never grant-approved (`AgentActions.GroupOf("undo_last_write") == null`), approval + readback as before.
4. Lock: unchanged; agent mode releases it and `PedalBusy()` blocks auto/manual connect while on.
5. No new tools; no raw MIDI/firmware/FX Lab; logs via `ConnectionLog`, not stdout.
6. Serialization: `one.WaitAsync()` in `CallAsync` (`GatewayTools.cs:112`), grant fetch inside it.
7. Refusal paths tested through the public interface (`AgentGrantTests`), except R1/R2.

## To confirm on the real pedal / running app

- App run as its apphost, mode on: one `edit_preset` writes without dialog, journal "aprobado por permiso", banner lists it.
- App run as `dotnet "GP200 Mac.dll"`: every write shows the dialog.
- Slot outside the ranges, IR into an occupied slot, `upload_snaptone`, undo: dialog.
- "Terminar modo agente" during a pending grant-approved write: refused with `cancelada` (D4).
- Quit, Cmd+Q, kill -9 with the mode on: next write asks; restart removes the dead socket.
- A late "Aplicar" (~45 s) stays inside Pi's 60 s; a queued second call gets the shorter remaining budget.
- After R1/R2 are fixed: a renamed binary under `Mac/bin/` and the apphost with `DOTNET_STARTUP_HOOKS` must NOT skip
  the dialog.
