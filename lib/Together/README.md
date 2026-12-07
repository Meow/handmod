Compile-time references for the multiplayer bridge (`src/TogetherBridge.cs`). Not committed, not shipped.

Optional: without them HandMod builds as a single-player mod, with no multiplayer sync.

Put these two files here, taken from `BepInEx/plugins/Together/` of a
[Casualties: Together release](https://github.com/creaturefeaturelarry/casualties-together/releases)
(the mod was written against 5.5.6):

- `CasualtiesMP.dll`
- `LiteNetLib.dll`

Not needed when `GameDir` points at a game install that already has Together in it.
