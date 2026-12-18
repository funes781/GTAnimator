# GTAnimator MCP server

GTAnimator ships a [Model Context Protocol](https://modelcontextprotocol.io) server, so an AI assistant or agent can
open animations, pose bones and check the result — for example *"rotate the ped's right arm by 90 degrees"*.

* **App open:** the server talks to the running GTAnimator window, so every edit appears on screen immediately
  (bones, timeline keys, the Properties panel).
* **App closed:** the server works headless on the same game files and can save a project file that the app opens later.

Both modes use exactly the same tools, so behaviour is identical.

## Setup

Build or download `GTAnimator.Mcp.exe` (it is in the release zip next to `GTAnimator.exe`), then register it with your client.

Claude Code:

```powershell
claude mcp add gtanimator -- "C:\path\to\GTAnimator.Mcp.exe"
```

Any client that uses a JSON config (Claude Desktop, Cursor, ...):

```json
{
  "mcpServers": {
    "gtanimator": { "command": "C:\\path\\to\\GTAnimator.Mcp.exe" }
  }
}
```

From source: `dotnet run --project src/GTAnimator.Mcp -c Release`.

The game folder is read from the GTAnimator settings (set it once in the app). Without the app, set the
`GTANIMATOR_GTAV` environment variable to your GTA V folder.

## Tools

| Tool | What it does |
| --- | --- |
| `status` | What is open: mode (live/headless), ped, animation, frame, undo state |
| `list_peds`, `list_animations` | Search game files by words |
| `load_ped`, `load_animation`, `list_clips` | Open a ped model, or an animation dictionary / `.ycd` / `.ycd.xml` |
| `new_animation` | Start an empty animation to author from scratch |
| `list_bones`, `get_bone`, `get_pose` | Inspect the skeleton: rotation, position, world position, local axes |
| `rotate_bone` | Turn a bone by an angle around an axis (local, parent or world space), on one frame, a range, ramped or held |
| `set_bone_rotation`, `set_bone_position`, `remove_keys` | Absolute values and key removal |
| `seek`, `select_bone` | Move the playhead / highlight a bone in the app |
| `undo`, `redo` | Revert edits made through the tools (up to 100) |
| `save_project`, `load_project` | `.gtanim.json` project files (the app opens them via File → Open) |

Bones can be named loosely: `SKEL_R_UpperArm`, `right upper arm`, `left elbow`, `r hand`, `left index 2`, a bone tag or `#69` (index).

### Conventions

* Angles are in degrees, positive is counter-clockwise looking at the origin from the axis tip (right-hand rule).
* In the model's world space a ped faces **-Y**, its right is **-X**, up is **+Z**. With `space: "world"` you can use the words
  `right`, `left`, `forward`, `back`, `up`, `down` (seen from the ped) instead of axes.
* `rotate_bone` is applied *on top of* the current pose. With only `frame` it edits one frame; with `end_frame` every frame in the
  range; `ramp` grows the turn from 0 to the full angle across the range; `hold` keeps the full angle until the end.
* Exporting to a game-ready `.ycd` is not implemented yet (see the roadmap); use `save_project` for now.

## Security

When GTAnimator is open it listens on `127.0.0.1` (a random port) for the MCP server. Every request must carry a secret token
stored in `%APPDATA%\GTAnimator\control.json`, requests carrying an `Origin` header (browsers) or a foreign `Host` are rejected,
and nothing is reachable from other computers. The file is removed when the app closes.
