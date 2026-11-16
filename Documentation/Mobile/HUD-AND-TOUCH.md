# Mobile landscape presentation

This is an opt-in mobile presentation branch over the original IMGUI game. Desktop entry bodies remain the default. `MobileClientPresentation.Enabled` is the only mode switch: mobile platform detection or explicit `MobileClientPresentation.Simulate = true` for an in-editor harness. Simulation is not persisted, and is false by default.

## Presentation and shared actions

- `GameHud.GuiOwner` chooses the mobile view once. `GameHud.Mobile` retains original avatar/health/mana, target actions, buffs, experience, raid/zone status and minimap resources; no replacement artwork is generated.
- The safe-area layout puts the movement stick at lower left, a larger attack control and four hotbar slots at lower right. Eight pages expose the original 30 hotbar entries. Unassigned final-page slots are inert. The original usability, cooldown, pet, item and skill admission remains in `GameHud.UseHotSlot`.
- A skill touch owns its finger until release or cancellation. Targeted skills begin preview on down, aim relative to the player from thumb displacement, and confirm on release; instant, single-target, pet and item actions wait for release. Dragging to the marked cancel area, OS touch cancellation, focus/pause, missing finger, orientation/safe-area change, or opening a modal cancels without releasing the skill.
- Smart-cast tap (skill released without dragging). With 智能施法 OFF a tap on a targeted skill still cancels (`SkillTargeting.Mobile.cs`, "tap and SmartCast off"); desktop input is unchanged. With smart cast ON a tap never auto-walks, queues, changes selection or starts auto-attack, and resolves as follows (`CombatWorld.MobileCasting.cs`):
  - Pressing a cooling skill shows the desktop chat line “该技能正在冷却中” with the same colour and 0.8 s throttle (items stay silent), and no preview starts.
  - Heading for fallbacks is the movement stick while it is held (screen up = map north), otherwise the facing octant; the neutral direction preview uses the same heading.
  - Assassin place-trap (10213–10217; authority `point` + `selfFallback`, or the legacy “放置” circle): the selected monster, else the nearest monster, inside the trap's own cast distance gets the trap at its feet (`UseSkillAt`); with none, the trap goes at the caster's feet. The server accepts `at` equal to the caster position and only checks the cast distance (no walkability check).
  - Point teleport (10432 幻影; authority `point` + `pointRequired`, self only, no area, or the legacy “移动至指定”): blink to the maximum cast distance along the heading. If the client collision mask predicts an unwalkable landing, show “落点无法到达” and send nothing. If the server later answers `NoTarget` (“没有可用的目标。”) within 3 s, the same tip is shown in addition to the chat line.
  - Direction skills (10005/10006/10021/10206 …): a target inside the footprint is still aimed at; without one, aim along the heading.
  - Ground (point) skills: an in-range target is still used. Otherwise the nearest monster within cast distance + area radius is used with the landing clamped to the range edge. Otherwise skills with cast distance ≤ 150 px (“short range”, e.g. 时之封印 10413 with range 100) land at the caster's feet, and longer ones land at the far point along the heading (400 px when the authority advertises no distance).
  - Single-target skills: a heal that cannot target enemies but can target self (`!targetEnemy && targetSelf && selfFallback`, or legacy friendly-only) casts on self while a monster/NPC is selected, matching desktop `TryFriendlyOrSelf`. Otherwise the existing selected → party member → nearest search and self fallback apply. When nothing can be cast: “目标太远” if the selected target is legal but out of range, otherwise “附近没有目标”.
  - An equipment variant that changes the cast mode while the button is held (e.g. 10327 鹰眼 becoming point-required) uses the release-time mode for a tap, so the fallbacks above apply; a drag aimed in the old mode is still cancelled.
- The map uses the full safe viewport for its original compact/full-map drawing. The four mobile map controls dispatch directly to original zoom, world-map and diagram actions. Original IMGUI map buttons are disabled while rendering this branch, preventing duplicate mouse-synthesis clicks. The compact map stays visible. Hover-only gate tips remain a desktop interaction, and legacy world-map dialogs still require device usability validation.
- Function buttons use the original control textures and activation functions. The expanded grid sits left of the map. Function expansion and expanded chat are mutually exclusive. Chat is compact at bottom center by default; expansion is centered. Chronological system and ordinary messages share the existing character-specific channel filter. This does not re-enable disabled message producers. Existing text/share guards and send rules are reused, and a reported keyboard occlusion area is respected.
- Legacy visible dialogs block mobile world and skill input across the screen until migrated. Plugin hit testing takes the actual pointer position. Mobile inventory registers its own panel. A touch that began on UI is never reclassified as a world touch after dragging away.

## Item workflows

- While trading, the mobile inventory detail action explicitly adds the selected stack or withdraws an offered stack. Split a stack first to trade only part of it. The desktop held-item drop and mobile button share lock/binding/fused-item checks and the existing offer sender. Own locking or either final confirmation blocks changes; the other side locking alone keeps the original editable-side semantics. Delayed fused-item approval is invalidated by a bag receipt, a new trade, changed partner or changed item.
- In the cube, mobile taps select a reserved cell. The explicit “取回选中” button releases that reservation and invalidates the quote without moving or spending inventory. Material quantity editing remains available; pending requests and confirmation dialogs block removal. Desktop left/right-click behavior stays available.
- Repair selection has a mobile “取消修理选物” control above the bag. It calls the original cancellation action and clears its input region immediately.

## Tests

From the repository with the managed toolchain activated:

```sh
source Documentation/tools/activate-dotnet-test-toolchain.sh
bash Tests/Mobile/run-layout-contract.sh
bash Tests/Mobile/run-chat-contract.sh
bash Tests/Mobile/run-touch-pointer-contract.sh
bash Tests/Mobile/run-item-gesture-contract.sh
bash Tests/Mobile/run-bag-offer-contract.sh
bash Tests/Mobile/run-repair-pick-contract.sh
bash Tests/Mobile/run-mobile-action-contract.sh
bash Tests/Mobile/run-mobile-cast-contract.sh
bash Tests/Mobile/run-move-cast-contract.sh
python3 Tests/Mobile/run-smart-tap-source-contract.py
bash Tests/Endgame/run-ui-contract.sh
bash Tests/Endgame/run-managed-compile.sh
python Documentation/tools/compile-current-presentation.py
```

The layout contract compiles the actual layout source against deterministic Unity data stubs, checks safe bounds and non-overlapping controls at four landscape aspect ratios, centered expanded chat, registered-panel ownership, and legacy modal gates. This is geometry/contract coverage, not Unity rendering.

The mobile action, cast and move-cast contracts compile the production mobile casting sources against stubs and cover each smart-tap fallback (traps, phantom blink and its NoTarget tip, direction, ground with the 150 px short-range rule, single-target tips, heal-on-self, cooldown tip and runtime mode change). `run-smart-tap-source-contract.py` pins the wiring: the smart-off cancel, the desktop-identical cooldown line, and the 0x8008 notice hook.

## Still requires Unity and device acceptance

No Android installation, Unity scene execution, touch-device run, or iOS build is established by the managed checks. Verify actual original texture appearance, touch target physical size, IMGUI function/chat button synthesis, two-finger movement plus skill gestures, interruption/reentry, keyboard/Chinese composition and keyboard-area reporting, map zoom/expansion/return, NPC dialogs, inventory actions, camera and movement synchronization, and desktop regression in the running client. Landscape is the supported initial layout. Existing non-inventory dialogs have safe input blocking but have not all been relaid out for mobile.
