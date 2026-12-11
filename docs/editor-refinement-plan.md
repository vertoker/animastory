# Editor refinement

The visual reference is the Malachite Clockworks Unity template. Use its neutral surfaces, blue accents, compact controls, and Settings layout.

## Iteration 1 · Window and Script

- [x] Restore the Animastory display name and place File beside it. Add F11, subdued caption button states and button tooltips.
- [x] Give formatting actions dedicated icons. Keep the callout picker on its own icon, put Undo and Redo in Edit, and keep the attachment action for timeline clips.
- [x] Use wheel and touch scrolling in the tool strip, put text size in a compact popover, and align nested task markers. Remove Markdown and wiki link interactions while preserving the original script text.

## Iteration 2 · Projects

- [x] Present Create Project and Open Project as the primary actions. Open the selected project manifest, add Refresh and Ctrl+R, and anchor actions over their card.
- [x] Separate the portable project ID from the Unicode display name. Load lightweight project metadata and optional PNG or JPEG artwork independently of the project data.

## Iteration 3 · Timeline and Inspector

- [x] Drive the playhead with elapsed time independent of decoded frames. Toggle selection on repeated taps. Open clip commands on right-click or touch hold, with timeline pans and scrubs still available.
- [x] Add horizontal numeric scrubbing with per-field increments and limits. Show timing in seconds.

## Iteration 4 · Session and saving

- [x] Add compact Devices, History and Info tabs. Label the local device and server, give device details, and reserve room for timestamps beside the scrollbar.
- [x] Show the dirty marker while local edits are being saved. Keep the local replica and confirm durable server checkpoints for connected projects.
- [x] Review branching, checkout, merge conflicts and buffer limits against the current data model and Bullet Hero. See the [history branching design](history-branching-design.md) for the protocol and test cases.

## Iteration 5 · Theme, Settings, and localization

- [x] Port the template's neutral palette and flat Settings layout with a desktop category sidebar and a compact mobile layout.
- [x] Use the original keyboard and mouse artwork in desktop Controls, with clickable keys, modifier filters, and grouped shortcut editing. Put guidance behind the help buttons.
- [x] Put the interactive diagrams in a single panel with the selected control's actions, a shortcut reset, and a live keyboard and mouse test.
- [x] Port the template's 26 physical keyboard profiles. Show the Windows input layout in Auto mode and save a manual profile for geometry or layout overrides.
- [x] Bundle English and 17 translations from DeepSeek Harness as independent UTF-8 resources. Use the template's locale identifiers and the November 2026 Steam language rankings to select the initial 18.
- [x] Verify language changes, placeholder integrity and the compact layout with a long translation on Android.

## Acceptance

- [x] Build Windows and Android. Run automated tests and exercise the changed paths through desktop MCP and on the Android emulator.
- [ ] Verify the HTTPS deployment separately from the local checkpoint and two-client tests. The public endpoint currently serves a certificate for another name.
- [x] Commit the editor changes on master.
