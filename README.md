# HandMod

BepInEx 5 plugin for Casualties: Unknown that gives every character a dominant hand.

- The main hand slot (top left) is drawn in the dominant hand whichever way the character faces.
  Stock always draws it in the arm nearest the camera, so a character turning left looks left-handed.
- Each player chooses right or left for their own character.
- Left-handed characters get a mirrored hand in minigames.
- No UI changes and no gameplay changes: slots, arm injuries and item rules are untouched.

| Dominant hand | Facing right | Facing left |
|---|---|---|
| Right (default) | main hand = near arm | main hand = far arm |
| Left | main hand = far arm | main hand = near arm |

## Install

Copy `bin/Release/HandMod.dll` to `<game>/BepInEx/plugins/`.

## Settings

`<game>/BepInEx/config/handmod.dominanthand.cfg`, created on first launch.

| Setting | Default | |
|---|---|---|
| `General.DominantHand` | `Right` | `Right` or `Left` |
| `General.ToggleKey` | none | key to switch hand while playing |
| `Visuals.FixHeldItemHand` | `true` | off = stock look |
| `Visuals.MirrorMinigameHand` | `true` | |
| `Debug.SwapInLateUpdate` | `false` | fallback timing, only if the fix shows no effect |
| `Debug.DumpArmRenderers` | `false` | logs each character's arm renderers once |

## Multiplayer (Casualties: Together)

Optional; the plugin works without it. With it, each client sends its own hand to the host, which
relays it, using Together's custom messages (`handmod.set`, `handmod.state`).

- You see another player's chosen hand only if you, they and the **host** all have HandMod.
- Players without HandMod are unaffected. They see everyone the stock way, and you see them as
  right-handed (with the facing fix applied on your screen).
- Making players without the mod see the corrected hand is not possible from a visual mod: their
  game draws every character from the synced slot and facing, so the item would really have to
  change inventory slots each time a character turns.

## How it works

The front arm (limbs 3-5) carries slot 0 and the back arm (limbs 6-8) slot 1. When the dominant
arm should be the far one, the sorting orders of the two arms and of everything parented to them
(held items, sleeves, wounds) are exchanged just before the cameras render and restored right
after. Nothing else ever reads the changed values.

Not changed: the hand art itself. Front and back hands use different sprites, and those stay with
their limb.

## Build

Needs the .NET SDK 8 (`nix shell nixpkgs#dotnet-sdk_8` works).

```sh
dotnet build HandMod.csproj -c Release      # -> bin/Release/HandMod.dll
dotnet run --project tests -c Release       # rule checks + game member check
```

Without a game install the build compiles against `stubs/Assembly-CSharp`, which holds only the
signatures used. To build against the real game, copy `HandMod.Local.props.example` to
`HandMod.Local.props` and set `GameDir`.

Multiplayer sync is compiled in only when `CasualtiesMP.dll` and `LiteNetLib.dll` are available:
put them in `lib/Together` (see the README there) or set `GameDir` to an install that has
Casualties: Together. Without them the build still succeeds and gives a single-player mod; the
build output says which one you got.
