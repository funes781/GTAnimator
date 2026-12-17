# GTAnimator roadmap

Progress is tracked in the [milestones](https://github.com/funes781/GTAnimator/milestones) and [issues](https://github.com/funes781/GTAnimator/issues). The order below is the priority order; 8 and 9 are optional.

## [1. UI/UX](https://github.com/funes781/GTAnimator/milestone/1)

Finish the interface so animating is comfortable.

- Undo and redo (Ctrl+Z / Ctrl+Y) (#1)
- Rotate and move bones with the mouse in the 3D view (#2)
- Keyframe editing on the timeline (#3)
- Interface cleanup (#4)

## [2. Props, animations and peds](https://github.com/funes781/GTAnimator/milestone/2)

Props in the scene, solid animation loading and export, better peds.

- Scene with multiple objects (peds and props at once) (#5)
- Project format: save and load (#6)
- Export to .ycd.xml (#7)
- Export to binary .ycd (ready for FiveM) (#8)
- Better animation loading (#9)
- Load props from the game and from files (.ydr / .yft / .xml) (#10)
- Textures on models (.ytd) (#11)
- Better ped loading (#12)
- Automated tests for readers and export (#13)

## [3. MCP and AI agents](https://github.com/funes781/GTAnimator/milestone/3)

AI can reliably create synchronized animations with props and 2–3 peds.

- Headless command engine (#14)
- MCP server (#15)
- Tools that help AI animate (#16)
- Synchronized scenes (2–3 peds + props) (#17)

## [4. Code generation](https://github.com/funes781/GTAnimator/milestone/4)

Ready-to-use animation + ped + prop code on request.

- Export a FiveM resource (#18)
- Code templates and preview before saving (#19)

## [5. Linux, Windows, macOS](https://github.com/funes781/GTAnimator/milestone/5)

The app runs on all three systems (later).

- Remove Windows-only dependencies (#20)
- Downloadable packages and automated builds (#21)
- Testing on Linux and macOS (#22)

## [6. Customization and quality of life](https://github.com/funes781/GTAnimator/milestone/6)

More settings and conveniences.

- Custom keyboard shortcuts (#23)
- Appearance settings (#24)
- Quality of life (#25)

## [7. RDR2 and other games](https://github.com/funes781/GTAnimator/milestone/7)

Support for more games.

- Separate game-specific code (#26)
- RDR2: read archives, animations and peds (#27)
- Other games (#28)

## [8. Import from Unity and motion capture (optional)](https://github.com/funes781/GTAnimator/milestone/8)

Bring motion from outside onto the GTA skeleton.

- Retargeting to the GTA skeleton (#29)
- Import FBX and BVH (#30)
- Import animations from Unity (#31)

## [9. Live motion capture suits (optional)](https://github.com/funes781/GTAnimator/milestone/9)

Motion from a suit shown directly on the ped.

- Research hardware and protocols (#32)
- Live preview and recording (#33)

## Dependencies

- The multi-object scene is the base for props, multi-ped scenes and MCP.
- MCP and code generation need animation export first.
- Motion capture suits need retargeting.
