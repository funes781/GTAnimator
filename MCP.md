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
| `describe_ped` | Where the joints are when the ped stands, floor level, arm and leg length, hand shape names |
| `animate` | Key poses in, finished animation out: hand and foot targets, palm and finger directions, body bend, easing, loops |
| `check_animation` | Finds arms going through the body, joints bending the wrong way, jerks, sliding or sinking feet, loops that jump |
| `render` | Pictures of chosen frames from several views, so the AI can see what it made |
| `list_props`, `attach_prop`, `remove_prop` | Give the ped an object (TV, box, phone) on a bone, placed and turned as asked; shown in pictures and checked against the body |
| `rotate_bone` | Turn a bone by an angle around an axis (local, parent or world space), on one frame, a range, ramped or held |
| `set_bone_rotation`, `set_bone_position`, `remove_keys` | Absolute values and key removal |
| `seek`, `select_bone` | Move the playhead / highlight a bone in the app |
| `undo`, `redo` | Revert edits made through the tools (up to 100) |
| `save_project`, `load_project` | `.gtanim.json` project files (the app opens them via File → Open) |

Bones can be named loosely: `SKEL_R_UpperArm`, `right upper arm`, `left elbow`, `r hand`, `left index 2`, a bone tag or `#69` (index).

## Making an animation

1. `load_ped` with `mp_m_freemode_01`, then `new_animation` with the length in frames (30 frames = 1 second).
2. `describe_ped` for the measurements.
3. `animate` with a few key poses. The AI says where the hands go and which way the palms face; the joint angles are
   solved and the frames in between are filled in.
4. Read the reported problems, look with `render`, adjust the keys and call `animate` again.
5. `save_project`.

A wave with the right hand:

```json
{ "clear": true, "loop": true, "keys": [
  { "frame": 0, "rest": true },
  { "frame": 22, "right_hand": { "to": { "from": "shoulder", "right": 0.22, "forward": 0.22, "up": 0.14 },
                                 "elbow": "down out", "palm": "forward", "fingers": "up", "shape": "open" },
                 "bones": [ { "bone": "head", "lean": 5 } ] },
  { "frame": 30, "right_hand": { "to": { "from": "shoulder", "right": 0.36, "forward": 0.2, "up": 0.11 }, "fingers": "up out" } },
  { "frame": 38, "right_hand": { "to": { "from": "shoulder", "right": 0.14, "forward": 0.24, "up": 0.13 }, "fingers": "up in" } },
  { "frame": 46, "right_hand": { "to": { "from": "shoulder", "right": 0.36, "forward": 0.2, "up": 0.11 }, "fingers": "up out" } },
  { "frame": 89, "rest": true }
] }
```

* A later key only says what changes; `rest` returns to relaxed standing.
* `plant_feet` keeps the feet in place while the pelvis or torso moves (squats, bows, dancing, jumps).
* `only` changes just the named parts (`right_arm`, `left_arm`, `arms`, `head`, `upper_body`, `legs` or a bone) and
  leaves the rest of the animation as it is.
* The bone `pelvis` in `animate` carries the whole body. (In GTA skeletons the spine does not hang on the pelvis, so the
  low-level tools move `SKEL_ROOT` for that.)
* `right`, `left` and `forward` are the ped's own, also in animations of the game, which face the other way. They do
  not turn along when a key turns the ped or puts it upside down.
* `easing`: `smooth` (default), `linear`, `ease_in`, `ease_out`, `ease_in_out`.
* One `animate` call is one undo step.

### Walking while doing something

An animation about a prop or a gesture is made standing. Walking is only added when asked for, and the AI asks when it
is not clear whether the player moves during it.

* **The player walks on their own:** animate only what differs, e.g. `"only": ["right_arm"]`. The game's movement keeps
  playing under it (FiveM: `TaskPlayAnim` with flag 49).
* **The animation has to walk by itself** (a cutscene, an NPC): do not key a walk by hand. Load the game's walk
  (`load_animation` with `move_m@generic`, clip `walk`) and put the arms on it with `animate` and `only`.

### Props

Pose the hands first, then `attach_prop`: say where the middle of the object is and which way its own axes point on that
frame. It follows the bone from there. A flat TV under the right arm:

```json
{ "name": "prop_tv_flat_03b", "bone": "right hand",
  "at": { "from": "chest", "right": 0.245, "down": 0.165 }, "axes": { "x": "forward", "z": "up" } }
```

`check_animation` reports fingers, hands, arms and body that go into the prop, tested against the ped's mesh.

For something held from below, use the hand shape `hook` with the fingers down and the palm towards the object, and
place the object so its lower edge rests on the knuckles (`get_pose` with `all`).

The prop is saved in the project file, so the app shows it when the project is opened. In the app it is listed in the
Properties panel; click it there or in the view to move it or remove it.

### Conventions

* Angles are in degrees, positive is counter-clockwise looking at the origin from the axis tip (right-hand rule).
* Seen by the tools a ped faces **-Y**, its right is **-X**, up is **+Z**. With `space: "world"` you can use the words
  `right`, `left`, `forward`, `back`, `up`, `down` (seen from the ped) instead of axes.
* `rotate_bone` is applied *on top of* the current pose. With only `frame` it edits one frame; with `end_frame` every frame in the
  range; `ramp` grows the turn from 0 to the full angle across the range; `hold` keeps the full angle until the end.
* Exporting to a game-ready `.ycd` is not implemented yet (see the roadmap); use `save_project` for now.

## Security

When GTAnimator is open it listens on `127.0.0.1` (a random port) for the MCP server. Every request must carry a secret token
stored in `%APPDATA%\GTAnimator\control.json`, requests carrying an `Origin` header (browsers) or a foreign `Host` are rejected,
and nothing is reachable from other computers. The file is removed when the app closes.
